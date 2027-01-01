// Both inputs have passed through the shader and refer to the same point in time.
// Keep the full blend intact for the correction mask. Reuse the center buffer for output.
sealed class AdaptiveBlend
{
    private readonly Size size;
    private readonly byte[] previous;
    private readonly sbyte[] activity;
    private readonly byte[] limit = new byte[256];
    private readonly int rampFrames;
    private readonly ScrollTracker? scrolling;
    private bool initialized;

    public AdaptiveBlend(Size size, LiveSettings settings)
    {
        this.size = size;
        if (settings.FollowScrolling)
            scrolling = new ScrollTracker(size, settings);
        int pixels = checked(size.Width * size.Height);
        previous = new byte[checked(pixels * 3)];
        activity = new sbyte[pixels];

        // Experimental tuning. Restore at most half the detail, fading to zero
        // between 6% and 16% of the shader's available channel range.
        double range = 255 * settings.Brightness / 100.0;
        for (int delta = 0; delta < limit.Length; delta++)
        {
            double t = Math.Clamp((delta / range - 0.06) / 0.10, 0, 1);
            limit[delta] = (byte)Math.Round(128 * (1 - t * t * (3 - 2 * t)));
        }
        rampFrames = (int)Math.Ceiling(0.25 * settings.TargetFps);
    }

    public byte[] Apply(byte[] full, byte[] center, PulseCorrection? pulses)
    {
        if (full.Length != previous.Length || center.Length != previous.Length)
            throw new ArgumentException("Expected two complete BGR frames.");

        if (!initialized)
        {
            center.CopyTo(previous, 0);
            initialized = true;
            return full;
        }

        // Match against the intact previous picture before any worker overwrites it.
        scrolling?.Measure(previous, center, pulses);

        // Most cells have no pulse. Only look up individual holds in affected cells.
        int columns = (size.Width + PulseMap.Cell - 1) / PulseMap.Cell;
        int rows = (size.Height + PulseMap.Cell - 1) / PulseMap.Cell;
        Parallel.For(0, rows, row =>
        {
            int top = row * PulseMap.Cell;
            int bottom = Math.Min(top + PulseMap.Cell, size.Height);
            for (int column = 0; column < columns; column++)
            {
                PulseCorrection? mask = pulses?.HoldsRegion(row * columns + column) == true ? pulses : null;
                int left = column * PulseMap.Cell;
                int right = Math.Min(left + PulseMap.Cell, size.Width);
                for (int y = top; y < bottom; y++)
                    BlendRow(full, center, y * size.Width + left, y * size.Width + right, mask);
            }
        });
        return center;
    }

    // BlendRow has saved the unmodified shader-only picture in previous. Use
    // center as scratch so the grid's own frame history stays independent.
    public byte[] ApplyScrollDetail(byte[] display, byte[] center) =>
        scrolling?.Restore(display, previous, center) ?? display;

    private void BlendRow(ReadOnlySpan<byte> full, Span<byte> center, int start, int end, PulseCorrection? mask)
    {
        int count = end - start;
        Span<byte> current = center.Slice(start * 3, count * 3);
        Span<byte> prior = previous.AsSpan(start * 3, current.Length);
        Span<sbyte> counters = activity.AsSpan(start, count);
        if (current.SequenceEqual(prior) && !counters.ContainsAnyExcept((sbyte)0))
        {
            // A stationary center can already have a future pulse in the blend.
            full.Slice(start * 3, current.Length).CopyTo(current);
            return;
        }

        for (int i = start; i < end; i++)
        {
            int p = i * 3;
            if (mask != null && mask.HoldsPixel(i))
            {
                center.Slice(p, 3).CopyTo(previous.AsSpan(p, 3));
                activity[i] = 0;
                full.Slice(p, 3).CopyTo(center.Slice(p, 3));
                continue;
            }
            // Check both a sudden step and distance from the long blend. One
            // changing channel is enough to keep all three on the same blend.
            int step = 0, distance = 0;
            for (int c = p; c < p + 3; c++)
            {
                int change = center[c] - previous[c];
                if (Math.Abs(change) > Math.Abs(step))
                    step = change;
                distance = Math.Max(distance, Math.Abs(center[c] - full[c]));
                previous[c] = center[c];
            }

            int weight = DetailWeight(i, step, distance);
            for (int c = p; c < p + 3; c++)
                center[c] = (byte)(full[c] + (center[c] - full[c]) * weight / 256);
        }
    }

    private int DetailWeight(int pixel, int step, int distance)
    {
        int maximum = limit[Math.Max(Math.Abs(step), distance)];
        if (maximum == 0)
        {
            activity[pixel] = 0;
            return 0;
        }

        // The sign stores the direction of the strongest channel. Repeated
        // reversals should lose detail faster than steady motion gains it.
        int last = activity[pixel];
        int change = step == 0 ? -1 : 1;
        if (step * last < 0)
            change = -2;
        int count = Math.Clamp(Math.Abs(last) + change, 0, 2 + rampFrames);
        int direction = Math.Sign(step == 0 ? last : step);
        activity[pixel] = (sbyte)(direction * count);

        // A single pulse on a still background has just two edges. The blend
        // itself can start changing before either edge, so only count center motion.
        return maximum * Math.Max(0, count - 2) / rampFrames;
    }
}
