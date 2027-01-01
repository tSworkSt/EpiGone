// Track a translation of the dimmed center picture. A moving stroke can be a
// large change at a fixed pixel while still matching its old position exactly.
sealed class ScrollTracker
{
    private const int Tile = AdaptiveGrid.RootSize, Reach = 16;
    private readonly Size size;
    private readonly int columns, rows, tolerance;
    private readonly Track[] tracks;
    private readonly byte[] weights;
    private bool active;

    private struct Track
    {
        public Point Shift;
        public int Count;
        public int Repeats;
    }

    public ScrollTracker(Size size, LiveSettings settings)
    {
        this.size = size;
        columns = (size.Width + Tile - 1) / Tile;
        rows = (size.Height + Tile - 1) / Tile;
        tracks = new Track[columns * rows];
        weights = new byte[checked(size.Width * size.Height)];
        tolerance = Math.Max(1, (int)Math.Round(0.03 * 255 * settings.Brightness / 100));
    }

    public void Measure(byte[] previous, byte[] current, PulseCorrection? pulses)
    {
        // Even a short track needs duplicate frames to decay. Only skip an entirely idle tracker.
        if (!Array.Exists(tracks, track => track.Count > 0) && previous.AsSpan().SequenceEqual(current))
            return;

        // The entire previous picture stays read-only until this pass finishes.
        Parallel.For(0, rows, row =>
        {
            for (int col = 0; col < columns; col++)
            {
                int left = col * Tile, top = row * Tile;
                Rectangle tile = new(left, top, Math.Min(Tile, size.Width - left), Math.Min(Tile, size.Height - top));
                ref Track track = ref tracks[row * columns + col];
                if (!FindShift(tile, previous, current, out Point shift) ||
                    (shift.IsEmpty && (track.Count == 0 || !Unchanged(tile, previous, current))))
                {
                    track = default;
                    continue;
                }

                // Allow one duplicate capture, then fade out on a real stop.
                if (shift.IsEmpty)
                {
                    if (++track.Repeats > 1)
                        track.Count--;
                }
                else
                {
                    bool sameDirection = shift.X * track.Shift.X + shift.Y * track.Shift.Y > 0;
                    track.Count = sameDirection ? Math.Min(5, track.Count + 1) : 1;
                    track.Shift = shift;
                    track.Repeats = 0;
                }
                if (track.Count > 2)
                    MatchPixels(tile, shift, (byte)(track.Count - 2), previous, current, pulses);
            }
        });
        active = Array.Exists(tracks, track => track.Count > 2);
    }

    private bool Unchanged(Rectangle tile, ReadOnlySpan<byte> before, ReadOnlySpan<byte> now)
    {
        for (int y = tile.Top; y < tile.Bottom; y++)
        {
            int p = (y * size.Width + tile.Left) * 3;
            if (!now.Slice(p, tile.Width * 3).SequenceEqual(before.Slice(p, tile.Width * 3)))
                return false;
        }
        return true;
    }

    private bool FindShift(Rectangle tile, ReadOnlySpan<byte> before, ReadOnlySpan<byte> now, out Point shift)
    {
        shift = default;
        // Overlap by one search radius so a line crossing a tile edge does
        // not lose its motion estimate. Score every candidate on the same area.
        Rectangle area = Rectangle.Intersect(Rectangle.Inflate(tile, Reach, Reach), new Rectangle(Reach, Reach,
            size.Width - 2 * Reach, size.Height - 2 * Reach));
        if (area.Width < 12 || area.Height < 12)
            return false;

        // Sparse green-channel samples keep the search cheap. A translating
        // pattern needs both entering and leaving edges in this neighborhood.
        int rise = 0, fall = 0;
        for (int y = area.Top; y < area.Bottom; y += 4)
        for (int x = area.Left + ((y / 4) % 4); x < area.Right; x += 4)
        {
            int p = (y * size.Width + x) * 3 + 1;
            int delta = now[p] - before[p];
            rise += Math.Max(0, delta);
            fall += Math.Max(0, -delta);
        }
        int error = rise + fall;
        if (error == 0)
            return true;
        if (Math.Min(rise, fall) < Math.Max(12 * tolerance, error / 5))
            return false;

        // Reject ambiguous matches such as two identical repeating stripes.
        // Stop scoring a candidate as soon as it cannot reduce error by 80%.
        int limit = error / 5;
        for (int offset = -Reach; offset <= Reach; offset++)
        {
            if (offset == 0)
                continue;
            for (int axis = 0; axis < 2; axis++)
            {
                int distance = 3 * (axis == 0 ? offset * size.Width : offset);
                int cost = 0;
                for (int y = area.Top; y < area.Bottom && cost <= limit; y += 4)
                for (int x = area.Left + ((y / 4) % 4); x < area.Right; x += 4)
                {
                    int p = (y * size.Width + x) * 3 + 1;
                    cost += Math.Abs(now[p] - before[p + distance]);
                    if (cost > limit)
                        break;
                }
                if (cost > limit)
                    continue;
                if (!shift.IsEmpty)
                    return false;
                shift = axis == 0 ? new Point(0, offset) : new Point(offset, 0);
            }
        }
        return !shift.IsEmpty;
    }

    private void MatchPixels(Rectangle tile, Point shift, byte weight, ReadOnlySpan<byte> before,
        ReadOnlySpan<byte> now, PulseCorrection? pulses)
    {
        int stride = (size.Width + PulseMap.Cell - 1) / PulseMap.Cell;
        int offset = 3 * (shift.Y * size.Width + shift.X);
        for (int top = tile.Top; top < tile.Bottom; top += PulseMap.Cell)
        for (int left = tile.Left; left < tile.Right; left += PulseMap.Cell)
        {
            int region = top / PulseMap.Cell * stride + left / PulseMap.Cell;
            PulseCorrection? mask = pulses?.HoldsRegion(region) == true ? pulses : null;
            int right = Math.Min(tile.Right, left + PulseMap.Cell);
            int bottom = Math.Min(tile.Bottom, top + PulseMap.Cell);
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                int pixel = y * size.Width + x;
                byte old = weights[pixel];
                weights[pixel] = 0;
                if ((mask != null && mask.HoldsPixel(pixel)) || x + shift.X < 0 || x + shift.X >= size.Width ||
                    y + shift.Y < 0 || y + shift.Y >= size.Height)
                    continue;
                if (shift.IsEmpty)
                {
                    weights[pixel] = Math.Min(old, weight);
                    continue;
                }
                int p = pixel * 3;
                // Even inside a good match, a new highlight or color change
                // must keep its original correction. Check all three channels.
                if (Math.Abs(now[p] - before[p + offset]) <= tolerance &&
                    Math.Abs(now[p + 1] - before[p + offset + 1]) <= tolerance &&
                    Math.Abs(now[p + 2] - before[p + offset + 2]) <= tolerance)
                    weights[pixel] = weight;
            }
        }
    }

    public byte[] Restore(byte[] display, byte[] current, byte[] output)
    {
        if (!active)
            return display;
        if (output != display)
            display.CopyTo(output, 0);

        // At most 3/8 of the difference from the aligned, already dimmed
        // center. No raw samples enter the picture and no extra delay is added.
        Parallel.For(0, rows, row =>
        {
            int bottom = Math.Min((row + 1) * Tile, size.Height);
            for (int col = 0; col < columns; col++)
            {
                if (tracks[row * columns + col].Count <= 2)
                    continue;
                int right = Math.Min((col + 1) * Tile, size.Width);
                for (int y = row * Tile; y < bottom; y++)
                for (int x = col * Tile; x < right; x++)
                {
                    int pixel = y * size.Width + x;
                    int weight = weights[pixel];
                    int p = pixel * 3;
                    for (int c = p; c < p + 3; c++)
                        output[c] = (byte)(display[c] + (current[c] - display[c]) * weight / 8);
                }
            }
        });
        return output;
    }
}
