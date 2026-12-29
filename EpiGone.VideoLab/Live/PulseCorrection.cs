// The detector sees the latest raw input. The picture for the same tick is already
// blended around the older frame whose pulse marks have just become available.
sealed class PulseCorrection
{
    private readonly Size size;
    private readonly PulseMap map;
    private readonly int[] remaining, tail;
    private readonly bool[] recovering, rowHeld;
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
        rowHeld = new bool[map.Rows];
        releaseStep = settings.PulseReleaseStep();
        // Keep the original one-second grid rate for confirmed pulses even when
        // the user lets ordinary changes through faster.
        riseLimit = settings.AdaptiveDamping ? releaseStep : 255;
        previous = new byte[checked(size.Width * size.Height * 3)];
        shown = new byte[previous.Length];
    }

    // Measure every capture while the picture history fills in FFmpeg or FrameWindow.
    public bool Observe(ReadOnlyMemory<byte> raw)
    {
        map.Measure(raw);
        if (warmup > 0)
        {
            warmup--;
            return false;
        }

        Array.Clear(rowHeld);
        for (int region = 0; region < remaining.Length; region++)
        {
            if (remaining[region] == 0 && map.PulseFrames[region] == 0)
                remaining[region] = map.UpcomingPulseFrames(region, radius);
            if (HoldsRegion(region))
                rowHeld[region / map.Columns] = true;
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

        // A quiet picture is already ready to present. The caller treats it as read-only.
        bool adjustFrame = rowHeld.AsSpan().Contains(true);
        if (adjustFrame)
            map.ForEachRow(row => ApplyRow(filtered, row));

        // Workers must finish reading the old input before we replace it.
        filtered.CopyTo(previous, 0);
        return adjustFrame ? shown : filtered;
    }

    private void ApplyRow(byte[] filtered, int row)
    {
        int top = row * PulseMap.Cell;
        int bottom = Math.Min(top + PulseMap.Cell, size.Height);
        if (!rowHeld[row])
        {
            int offset = top * size.Width * 3;
            int length = (bottom - top) * size.Width * 3;
            filtered.AsSpan(offset, length).CopyTo(shown.AsSpan(offset));
            return;
        }

        ReadOnlySpan<int> durations = map.PulseFrames;
        int region = row * map.Columns;
        for (int left = 0; left < size.Width; left += PulseMap.Cell, region++)
        {
            // Overlapping pulses extend coverage without multiplying the correction.
            int frames = Math.Max(remaining[region], durations[region]);
            bool active = frames > 0;
            bool adjust = active || recovering[region];
            bool localRecovery = !active && recovering[region] && tail[region] == 0;
            // Only a recovering cell displayed less than its previous input.
            // After a quiet frame, shown may still contain an older picture.
            byte[] lastOutput = recovering[region] ? shown : previous;
            bool heldBack = false;
            int bytes = Math.Min(PulseMap.Cell, size.Width - left) * 3;
            for (int y = top; y < bottom; y++)
            {
                int start = (y * size.Width + left) * 3;
                if (!adjust)
                {
                    filtered.AsSpan(start, bytes).CopyTo(shown.AsSpan(start));
                    continue;
                }

                for (int pixel = start; pixel < start + bytes; pixel += 3)
                {
                    // Once the pulse and its blend tail have passed, a pixel that
                    // already caught up can follow new motion. Keep BGR together.
                    if (localRecovery && lastOutput.AsSpan(pixel, 3).SequenceEqual(previous.AsSpan(pixel, 3)))
                    {
                        filtered.AsSpan(pixel, 3).CopyTo(shown.AsSpan(pixel, 3));
                        continue;
                    }

                    for (int p = pixel; p < pixel + 3; p++)
                    {
                        int change = filtered[p] - previous[p];
                        // A falling blend can repeat a rounded byte. Wait out that tail
                        // before releasing on a flat level, or it can create a second rise.
                        int advance = 0;
                        if (active)
                            advance = Math.Clamp(change, 0, riseLimit) / 2;
                        else if (change > 0 || (change == 0 && tail[region] == 0))
                            advance = Math.Clamp(change, releaseStep, riseLimit);
                        shown[p] = (byte)Math.Min(filtered[p], lastOutput[p] + advance);
                        heldBack |= shown[p] < filtered[p];
                    }
                }
            }
            remaining[region] = active ? frames - 1 : 0;
            // A tail can only influence recovery while a channel is held back.
            tail[region] = !heldBack ? 0 : active ? radius : Math.Max(0, tail[region] - 1);
            recovering[region] = heldBack;
        }
    }
}
