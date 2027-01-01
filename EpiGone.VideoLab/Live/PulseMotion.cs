// A cell can brighten because an existing shape crossed it. Estimate a
// translation at the rise, then verify each bright pixel along its own path.
readonly record struct PulseMotion(int X, int Y)
{
    // At larger displacements a flash and a passing edge can look alike.
    // Test the half-cell boundary too so a fast edge isn't rounded down
    // to the nearest slower match, but only accept shorter displacements.
    private const int Side = 24, Reach = PulseMap.Cell / 2, Tolerance = 8;
    private const int Contrast = (int)(PulseMap.Threshold * 255);
    private static readonly Point[] Axes = [new(1, 0), new(0, 1), new(1, 1), new(1, -1)];

    public static PulseMotion Find(Size size, int left, int top, ReadOnlySpan<byte> before,
        ReadOnlySpan<byte> rise, ReadOnlySpan<byte> next)
    {
        if (size.Width < Side || size.Height < Side)
            return default;

        // Include a little of the surroundings. Stagger the samples to avoid
        // always testing the same columns on an edge moving a few pixels.
        int x0 = Math.Clamp(left - 4, 0, size.Width - Side);
        int y0 = Math.Clamp(top - 4, 0, size.Height - Side);
        Span<int> samples = stackalloc int[36];
        int low = 255, high = 0, pastError = 0, futureError = 0;
        for (int y = 0; y < 6; y++)
        for (int x = 0; x < 6; x++)
        {
            int p = (y0 + 4 * y + x % 4) * size.Width + x0 + 4 * x + y % 4;
            samples[6 * y + x] = p;
            int value = rise[p];
            low = Math.Min(low, value);
            high = Math.Max(high, value);
            pastError += Math.Abs(before[p] - value);
            futureError += Math.Abs(next[p] - value);
        }
        if (high - low < Contrast || Math.Min(pastError, futureError) < Contrast)
            return default;

        // Require a good fit on BOTH sides of the rise, and at least a 75%
        // reduction in error relative to a stationary patch on each side.
        int pastLimit = Math.Min(Tolerance * samples.Length, pastError / 4);
        int futureLimit = Math.Min(Tolerance * samples.Length, futureError / 4);
        int maxX = Math.Min(Reach, Math.Min(x0, size.Width - x0 - Side));
        int maxY = Math.Min(Reach, Math.Min(y0, size.Height - y0 - Side));
        int best = int.MaxValue;
        PulseMotion motion = default;
        bool ambiguous = false;
        foreach (Point axis in Axes)
        {
            int distance = axis.Y == 0 ? maxX : axis.X == 0 ? maxY : Math.Min(maxX, maxY);
            for (int step = -distance; step <= distance; step++)
            {
                if (step == 0)
                    continue;
                int dx = step * axis.X, dy = step * axis.Y;
                int offset = dy * size.Width + dx;
                int past = 0, future = 0;
                foreach (int p in samples)
                {
                    past += Math.Abs(before[p - offset] - rise[p]);
                    future += Math.Abs(next[p + offset] - rise[p]);
                    if (past > pastLimit || future > futureLimit || past + future > best)
                        break;
                }
                if (past > pastLimit || future > futureLimit || past + future > best)
                    continue;
                if (past + future == best)
                {
                    // Opposing matches are common in reversing stripes.
                    if (dx * motion.X + dy * motion.Y <= 0)
                        ambiguous = true;
                    continue;
                }
                best = past + future;
                motion = new PulseMotion(dx, dy);
                ambiguous = false;
            }
        }
        int distanceSquared = motion.X * motion.X + motion.Y * motion.Y;
        return ambiguous || distanceSquared >= Reach * Reach ? default : motion;
    }

    public bool Carries(PulseMap map, Size size, int lead, int verifyThrough,
        int x, int y, int peakTime, byte peak)
    {
        // The mask skips samples that belong to nested pulses. A moving flat
        // patch may already have reached this pixel during that interval.
        while (peakTime > 0 && map.PixelLevels(lead + peakTime - 1)[y * size.Width + x] == peak)
            peakTime--;

        // A flash on a moving object can share the object's direction. Require
        // its level to match from before the rise through the actual return.
        for (int t = -1; t <= verifyThrough; t++)
        {
            int px = x + (t - peakTime) * X;
            int py = y + (t - peakTime) * Y;
            if ((uint)px >= size.Width || (uint)py >= size.Height ||
                Math.Abs(map.PixelLevels(lead + t)[py * size.Width + px] - peak) > Tolerance)
                return false;
        }
        return true;
    }
}
