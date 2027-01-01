// A cell can brighten because an existing shape crossed it. Estimate a
// translation at the rise, then verify each bright pixel along its own path.
readonly record struct PulseMotion(int X, int Y)
{
    private const int Side = 24, HalfCell = PulseMap.Cell / 2, MaxSpeed = 12;
    internal const int Tolerance = 8;
    private const int Contrast = (int)(PulseMap.Threshold * 255);
    private static readonly Point[] Axes = [new(1, 0), new(0, 1), new(1, 1), new(1, -1)];

    // Roughly halfway in angle between a straight and a diagonal ten-pixel move.
    private static readonly Point[] Slants =
        [new(9, 4), new(4, 9), new(-4, 9), new(-9, 4), new(-9, -4), new(-4, -9), new(4, -9), new(9, -4)];

    private int SpeedSquared => X * X + Y * Y;
    private bool Fast => SpeedSquared >= HalfCell * HalfCell;

    public static PulseMotion Find(Size size, int left, int top, PulseMap map, int lead, bool continuation = false)
    {
        if (size.Width < Side || size.Height < Side)
            return default;

        int anchor = continuation ? lead - 1 : lead;
        ReadOnlySpan<byte> before = map.PixelLevels(anchor - 1);
        ReadOnlySpan<byte> rise = map.PixelLevels(anchor);
        ReadOnlySpan<byte> next = map.PixelLevels(anchor + 1);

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
        // Include one step beyond the limit so a faster edge can win the
        // search and be rejected instead of rounding down to a slower fit.
        int reach = lead > 0 ? MaxSpeed + 1 : HalfCell;
        int maxX = Math.Min(reach, Math.Min(x0, size.Width - x0 - Side));
        int maxY = Math.Min(reach, Math.Min(y0, size.Height - y0 - Side));
        MatchSearch search = new(size.Width, pastLimit, futureLimit);
        foreach (Point axis in Axes)
        {
            int distance = axis.Y == 0 ? maxX : axis.X == 0 ? maxY : Math.Min(maxX, maxY);
            for (int step = -distance; step <= distance; step++)
                if (step != 0)
                    search.TryShift(step * axis.X, step * axis.Y, samples, before, rise, next);
        }

        if (lead > 0 && search.CanRefine)
        {
            foreach (Point shift in Slants)
                if (Math.Abs(shift.X) <= maxX && Math.Abs(shift.Y) <= maxY)
                    search.TryShift(shift.X, shift.Y, samples, before, rise, next);
        }

        // Search a small diamond around the best direction, e.g. (5, 0)
        // can lead to (5, 2). Skip the axes we have already checked.
        PulseMotion seed = search.RefinementCenter;
        if (seed != default)
        {
            const int radius = HalfCell / 2;
            for (int dy = seed.Y - radius; dy <= seed.Y + radius; dy++)
            {
                if (dy == 0 || Math.Abs(dy) > maxY)
                    continue;
                int remaining = radius - Math.Abs(dy - seed.Y);
                for (int dx = seed.X - remaining; dx <= seed.X + remaining; dx++)
                    if (dx != 0 && Math.Abs(dx) <= maxX && Math.Abs(dx) != Math.Abs(dy))
                        search.TryShift(dx, dy, samples, before, rise, next);
            }
        }

        PulseMotion motion = search.Match;
        if (!motion.Fast)
            return continuation ? default : motion;
        if (lead == 0 || motion.SpeedSquared > MaxSpeed * MaxSpeed)
            return default;

        // Fast motion needs five consistent pictures. Check the sampled
        // patch from two frames before this rise to two frames after.
        // On a second rise the first one is the anchor for the same path.
        for (int t = lead - 2; t <= lead + 2; t++)
        {
            if (t != anchor && !motion.Matches(size, x0, y0, samples, rise, map.PixelLevels(t), t - anchor))
                return default;
        }
        return motion;
    }

    private bool Matches(Size size, int x0, int y0, ReadOnlySpan<int> samples,
        ReadOnlySpan<byte> rise, ReadOnlySpan<byte> target, int steps)
    {
        int x = x0 + steps * X, y = y0 + steps * Y;
        bool clipped = x < 0 || y < 0 || x + Side > size.Width || y + Side > size.Height;
        int visible = 0;
        int offset = steps * (Y * size.Width + X);
        foreach (int p in samples)
        {
            if (clipped && ((uint)(p % size.Width + steps * X) >= size.Width ||
                            (uint)(p / size.Width + steps * Y) >= size.Height))
                continue;
            if (Math.Abs(target[p + offset] - rise[p]) > Tolerance)
                return false;
            visible++;
        }
        // Near a window edge, require at least two thirds of the patch.
        return visible * 3 >= samples.Length * 2;
    }

    private struct MatchSearch(int width, int pastLimit, int futureLimit)
    {
        private PulseMotion seed, best;
        private bool ambiguous;
        private int bestError = int.MaxValue;
        // Allow twice the combined error only for finding a starting point.
        private int seedError = 2 * (pastLimit + futureLimit);

        // Preserve exact axis matches and avoid guessing between opposite directions.
        public readonly bool CanRefine => bestError > 0 && !ambiguous;
        public readonly PulseMotion RefinementCenter => CanRefine ? seed : default;
        public readonly PulseMotion Match => ambiguous ? default : best;

        public void TryShift(int dx, int dy, ReadOnlySpan<int> samples,
            ReadOnlySpan<byte> before, ReadOnlySpan<byte> rise, ReadOnlySpan<byte> next)
        {
            int offset = dy * width + dx;
            int past = 0, future = 0;
            int limit = bestError == int.MaxValue ? Math.Max(seedError, pastLimit + futureLimit) : bestError;
            foreach (int p in samples)
            {
                past += Math.Abs(before[p - offset] - rise[p]);
                future += Math.Abs(next[p + offset] - rise[p]);
                if (past + future > limit)
                    return;
            }

            // An approximate fit can guide the search. Only the original
            // two-sided limits can qualify a shift for the per-pixel check.
            int error = past + future;
            if (error < seedError)
            {
                seedError = error;
                seed = new PulseMotion(dx, dy);
            }
            if (past > pastLimit || future > futureLimit)
                return;
            if (error == bestError)
            {
                // Opposing matches are common in reversing stripes.
                if (dx * best.X + dy * best.Y <= 0)
                    ambiguous = true;
                return;
            }
            bestError = error;
            best = new PulseMotion(dx, dy);
            ambiguous = false;
        }
    }

    public bool Carries(PulseMap map, Size size, int lead, int verifyThrough,
        int x, int y, int peakTime, byte peak)
    {
        // The mask skips samples that belong to nested pulses. A moving flat
        // patch may already have reached this pixel during that interval.
        while (peakTime > 0 && map.PixelLevels(lead + peakTime - 1)[y * size.Width + x] == peak)
            peakTime--;

        // A moving flash can share the object's direction. Check the
        // brightness along every visible part of this pixel's path.
        bool fast = Fast;
        int visible = 0;
        for (int t = fast ? -2 : -1; t <= verifyThrough; t++)
        {
            int px = x + (t - peakTime) * X;
            int py = y + (t - peakTime) * Y;
            if ((uint)px >= size.Width || (uint)py >= size.Height)
            {
                // Even at an edge we need this light to exist before the
                // rise and remain in view for at least one step past its peak.
                if (!fast || (t >= -1 && t <= peakTime + 1))
                    return false;
                continue;
            }
            if (Math.Abs(map.PixelLevels(lead + t)[py * size.Width + px] - peak) > Tolerance)
                return false;
            visible++;
        }
        return !fast || visible >= 5;
    }
}
