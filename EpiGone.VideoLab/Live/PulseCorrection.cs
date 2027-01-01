// Observe the raw input before restoring detail. Apply the same per-pixel
// decisions to the finished, delayed picture after the grid and scroll passes.
sealed class PulseCorrection
{
    private readonly Size size;
    private readonly PulseMap map;
    private readonly bool[] regionHeld, rowHeld;
    private readonly int radius, delay, releaseStep, riseLimit, motionLimit;
    private readonly byte[] previous, shown;
    private long center;

    // One countdown per pixel, shared by its BGR channels. Zero is free, one
    // means catch-up, the next radius steps cover the blend tail. Higher values
    // include the lead-in and the pulse itself. At most 60 + 60 + 1 steps.
    // The countdown fits in seven bits. The top bit records whether every
    // overlapping hold on this pixel agrees about steady movement.
    private const int Moving = 128, Countdown = 127;
    private const int Threshold = (int)(PulseMap.Threshold * 255);
    private readonly byte[] holds;

    // Confirmed rises for the delayed picture. Unlike holds, these exclude
    // early blending and recovery. Consume before the next Observe call.
    public ReadOnlySpan<int> PulseFrames => map.PulseFrames;

    public PulseCorrection(Size size, LiveSettings settings)
    {
        this.size = size;
        delay = settings.PictureDelayFrames();
        center = -delay - 1;
        map = new PulseMap(size, settings.TargetFps, settings.LookaheadFrames(), delay, trackPixels: true);
        radius = settings.SmoothingFrames();
        regionHeld = new bool[map.RegionCount];
        rowHeld = new bool[map.Rows];
        releaseStep = settings.PulseReleaseStep();
        // Keep the original one-second rate unless steady movement is verified.
        riseLimit = settings.AdaptiveDamping ? releaseStep : 255;
        motionLimit = settings.DampingStep();
        previous = new byte[checked(size.Width * size.Height * 3)];
        shown = new byte[previous.Length];
        holds = new byte[previous.Length / 3];
    }

    public bool Observe(ReadOnlyMemory<byte> raw)
    {
        map.Measure(raw);
        center++;
        if (center < 0)
            return false;

        // Frame zero has no preceding sample. On the first complete window,
        // include all confirmed rises that are already touching the blend.
        if (center > 0)
            map.ForEachRow(ObserveRow);
        return true;
    }

    private void ObserveRow(int row)
    {
        int lastLead = Math.Min(radius, delay - 1);
        for (int col = 0; col < map.Columns; col++)
        {
            int region = row * map.Columns + col;
            for (int lead = 0; lead <= lastLead; lead++)
            {
                int duration = map.PulseDuration(region, lead);
                if (duration == 0)
                    continue;

                // Schedule once, when the rise first enters the blend or the
                // confirming drop has just arrived. Overlapping rises can select
                // different pixels in the same cell.
                if (center > 1 && lead < radius && lead + duration < delay)
                    continue;
                MarkPulse(region, col * PulseMap.Cell, row * PulseMap.Cell, lead, duration);
                regionHeld[region] = rowHeld[row] = true;
            }
        }
    }

    private void MarkPulse(int region, int left, int top, int lead, int duration)
    {
        // A separate rise owns its own pixels until it returns. Resume at
        // that return in case the original flash has moved in the meantime.
        Span<int> samples = stackalloc int[duration - 1];
        int count = 0;
        for (int offset = 1; offset < duration;)
        {
            int nested = map.PulseDuration(region, lead + offset);
            if (nested == 0)
                samples[count++] = lead + offset;
            offset += Math.Max(1, nested);
        }

        ReadOnlySpan<byte> before = map.PixelLevels(lead - 1);
        ReadOnlySpan<byte> rise = map.PixelLevels(lead);
        ReadOnlySpan<byte> after = map.PixelLevels(lead + duration);
        PulseMotion motion = default;
        if (motionLimit > riseLimit && duration >= 2)
        {
            if (duration >= 3)
                motion = PulseMotion.Find(size, left, top, map, lead);
            // A fast edge can fill one cell in two rises. A brief second
            // rise must continue the first one's path to qualify.
            if (motion == default && lead > 0 && map.PulseDuration(region, lead - 1) >= 3)
                motion = PulseMotion.Find(size, left, top, map, lead, continuation: true);
        }
        // A later flash can already contribute to the centered blend.
        int verifyThrough = Math.Min(duration + radius, delay - lead);
        byte untilRelease = checked((byte)(lead + duration + radius + 1));
        int bottom = Math.Min(top + PulseMap.Cell, size.Height);
        int width = Math.Min(PulseMap.Cell, size.Width - left);
        Span<byte> peaks = stackalloc byte[PulseMap.Cell];
        Span<byte> peakTimes = stackalloc byte[PulseMap.Cell];
        for (int y = top; y < bottom; y++)
        {
            int start = y * size.Width + left;
            // A bright object can move inside the cell without a second
            // regional rise. Include every position along that path.
            rise.Slice(start, width).CopyTo(peaks);
            peakTimes.Clear();
            foreach (int sample in samples[..count])
            {
                ReadOnlySpan<byte> line = map.PixelLevels(sample).Slice(start, width);
                for (int x = 0; x < width; x++)
                {
                    if (line[x] <= peaks[x])
                        continue;
                    peaks[x] = line[x];
                    peakTimes[x] = (byte)(sample - lead);
                }
            }

            for (int x = 0; x < width; x++)
            {
                int pixel = start + x;
                if (!Participates(before[pixel], peaks[x], after[pixel]))
                    continue;
                // A quiet frame is returned directly, so shown can be stale.
                if (holds[pixel] == 0)
                    previous.AsSpan(pixel * 3, 3).CopyTo(shown.AsSpan(pixel * 3, 3));
                int prior = holds[pixel];
                bool moving = motion != default && (prior == 0 || (prior & Moving) != 0) &&
                    motion.Carries(map, size, lead, verifyThrough, left + x, y, peakTimes[x], peaks[x]);
                int phase = Math.Max(prior & Countdown, untilRelease);
                holds[pixel] = (byte)(phase | (moving ? Moving : 0));
            }
        }
    }

    private static bool Participates(byte before, byte peak, byte after)
    {
        // Keep even weak excursions that actually reversed. A strong rise can
        // still be high when another part of the cell returns first.
        return peak > before && (peak > after || peak - before >= Threshold);
    }

    // Read-only between Observe and Apply. Regions are just a fast skip.
    public bool HoldsRegion(int region) => regionHeld[region];
    public bool HoldsPixel(int pixel) => holds[pixel] != 0;

    public byte[] Apply(byte[] filtered)
    {
        if (filtered.Length != previous.Length)
            throw new ArgumentException("Expected one complete BGR frame.", nameof(filtered));

        bool adjustFrame = rowHeld.AsSpan().Contains(true);
        if (adjustFrame)
            map.ForEachRow(row => ApplyRow(filtered, row));

        filtered.CopyTo(previous, 0);
        return adjustFrame ? shown : filtered;
    }

    private void ApplyRow(byte[] filtered, int row)
    {
        int top = row * PulseMap.Cell;
        int bottom = Math.Min(top + PulseMap.Cell, size.Height);
        int offset = top * size.Width * 3;
        int length = (bottom - top) * size.Width * 3;
        if (!rowHeld[row])
        {
            filtered.AsSpan(offset, length).CopyTo(shown.AsSpan(offset));
            return;
        }

        rowHeld[row] = false;
        int region = row * map.Columns;
        for (int left = 0; left < size.Width; left += PulseMap.Cell, region++)
        {
            int width = Math.Min(PulseMap.Cell, size.Width - left);
            bool stillHeld = false;
            for (int y = top; y < bottom; y++)
            {
                int start = y * size.Width + left;
                if (!regionHeld[region])
                {
                    filtered.AsSpan(start * 3, width * 3).CopyTo(shown.AsSpan(start * 3, width * 3));
                    continue;
                }

                for (int pixel = start; pixel < start + width; pixel++)
                {
                    if (holds[pixel] == 0)
                        filtered.AsSpan(pixel * 3, 3).CopyTo(shown.AsSpan(pixel * 3, 3));
                    else
                        stillHeld |= ApplyPixel(filtered, pixel);
                }
            }
            regionHeld[region] = stillHeld;
            rowHeld[row] |= stillHeld;
        }
    }

    // The motion check follows the object. As it leaves, a separate flash
    // at the old screen position can be too small to raise the cell average.
    private int TrailingFlashHold(int pixel, int phase)
    {
        // A moving hold needs at least three buffered frames, including
        // the lead frame for a two-sample continuation.
        for (int duration = 1; duration <= 2; duration++)
        {
            int lead = Math.Min(radius, delay - duration);
            // Only check new rises at or after the expected drop, as soon
            // as they enter the blend and their return is available.
            if (phase > lead + radius + 1)
                continue;

            int before = map.PixelLevels(lead - 1)[pixel];
            int peak = map.PixelLevels(lead)[pixel];
            if (peak - before <= Threshold)
                continue;

            // A textured edge can also brighten and then reveal a very
            // different background. Look for a return to the same level.
            int after = map.PixelLevels(lead + duration)[pixel];
            if (peak - after > Threshold && Math.Abs(before - after) <= PulseMotion.Tolerance)
                return lead + duration + radius + 1;
        }
        return 0;
    }

    private bool ApplyPixel(byte[] filtered, int pixel)
    {
        int phase = holds[pixel] & Countdown;
        int moving = holds[pixel] & Moving;
        int drop = phase - radius - 1;
        bool active = drop > 0;
        // The last radius steps of the active hold can blend in the drop.
        if (active && moving != 0 && phase <= 2 * radius + 1)
        {
            int flashHold = TrailingFlashHold(pixel, phase);
            if (flashHold > 0)
            {
                phase = flashHold;
                moving = 0;
            }
        }

        // A second rise after the drop can prop up the old bright object.
        // Recheck the blend tail as more of it arrives. Withdraw the faster
        // rate without extending the hold for an unconfirmed rise.
        if (active && moving != 0 && radius > 0 && delay > drop)
        {
            int tail = Math.Min(delay, drop + radius);
            if (map.PixelLevels(tail)[pixel] - map.PixelLevels(drop)[pixel] > Threshold)
                moving = 0;
        }

        bool behind = false;
        int start = pixel * 3;
        for (int p = start; p < start + 3; p++)
        {
            int change = filtered[p] - previous[p];
            // Repeated levels on a falling blend tail must not start another rise.
            int advance = 0;
            if (active)
            {
                // Even a matched object gets only part of the filtered rise.
                advance = moving != 0 ? Math.Clamp(change, 0, motionLimit) * 3 / 4
                                     : Math.Clamp(change, 0, riseLimit) / 2;
            }
            else if (change > 0 || (change == 0 && phase == 1))
                advance = Math.Clamp(change, releaseStep, riseLimit);
            shown[p] = (byte)Math.Min(filtered[p], shown[p] + advance);
            behind |= shown[p] < filtered[p];
        }

        int next = Math.Max(1, phase - 1);
        holds[pixel] = next == 1 && !behind ? (byte)0 : (byte)(next | moving);
        return holds[pixel] != 0;
    }
}
