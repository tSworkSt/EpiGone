// The detector sees the latest raw input. The picture for the same tick is already
// blended around the older frame whose pulse marks have just become available.
sealed class PulseCorrection
{
    private readonly Size size;
    private readonly PulseMap map;
    private readonly int[] remaining, tail;
    private readonly bool[] recovering;
    private readonly int radius, releaseStep, riseLimit;
    private readonly byte[] previous, shown;
    private int warmup;

    public PulseCorrection(Size size, LiveSettings settings)
    {
        this.size = size;
        warmup = settings.PictureDelayFrames();
        map = new PulseMap(size, settings.TargetFps, settings.LookaheadFrames(), warmup);
        radius = settings.SmoothingFrames();
        remaining = new int[map.RegionCount];
        tail = new int[map.RegionCount];
        recovering = new bool[map.RegionCount];
        releaseStep = settings.PulseReleaseStep();
        // Keep the original one-second grid rate for confirmed pulses even when
        // the user lets ordinary changes through faster.
        riseLimit = settings.AdaptiveDamping ? releaseStep : 255;
        previous = new byte[checked(size.Width * size.Height * 3)];
        shown = new byte[previous.Length];
    }

    // Discard exactly the pictures FFmpeg would normally trim. Keep their measurements.
    public bool Observe(ReadOnlySpan<byte> raw)
    {
        map.Measure(raw);
        if (warmup > 0)
        {
            warmup--;
            return false;
        }

        for (int region = 0; region < remaining.Length; region++)
        {
            if (remaining[region] == 0 && map.PulseFrames[region] == 0)
                remaining[region] = map.UpcomingPulseFrames(region, radius);
        }
        return true;
    }

    // Called after Observe and before Apply advances this frame's correction.
    public bool HoldsRegion(int region) =>
        map.PulseFrames[region] > 0 || remaining[region] > 0 || recovering[region];

    public byte[] Apply(byte[] filtered)
    {
        if (filtered.Length != previous.Length)
            throw new ArgumentException("Expected one complete BGR frame.", nameof(filtered));

        ReadOnlySpan<int> durations = map.PulseFrames;
        int region = 0;
        for (int top = 0; top < size.Height; top += PulseMap.Cell)
        for (int left = 0; left < size.Width; left += PulseMap.Cell, region++)
        {
            // Overlapping pulses extend coverage without multiplying the correction.
            int frames = Math.Max(remaining[region], durations[region]);
            bool active = frames > 0;
            bool adjust = active || recovering[region];
            bool heldBack = false;
            int bytes = Math.Min(PulseMap.Cell, size.Width - left) * 3;
            for (int y = top; y < Math.Min(top + PulseMap.Cell, size.Height); y++)
            {
                int start = (y * size.Width + left) * 3;
                if (!adjust)
                {
                    filtered.AsSpan(start, bytes).CopyTo(shown.AsSpan(start));
                    continue;
                }

                for (int p = start; p < start + bytes; p++)
                {
                    int change = filtered[p] - previous[p];
                    // A falling blend can repeat a rounded byte. Wait out that tail
                    // before releasing on a flat level, or it can create a second rise.
                    int advance = 0;
                    if (active)
                        advance = Math.Clamp(change, 0, riseLimit) / 2;
                    else if (change > 0 || (change == 0 && tail[region] == 0))
                        advance = Math.Clamp(change, releaseStep, riseLimit);
                    shown[p] = (byte)Math.Min(filtered[p], shown[p] + advance);
                    heldBack |= shown[p] < filtered[p];
                }
            }
            remaining[region] = active ? frames - 1 : 0;
            tail[region] = active ? radius : Math.Max(0, tail[region] - 1);
            recovering[region] = heldBack;
        }
        // Keep the unmodified filter history independent of our displayed result.
        filtered.CopyTo(previous, 0);
        return shown;
    }
}
