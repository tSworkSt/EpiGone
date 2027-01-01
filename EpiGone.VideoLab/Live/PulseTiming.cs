// Evidence about the timing of confirmed pulses, never a decision to bypass correction.
[Flags]
enum PulsePattern : byte { Unclear = 0, Travel = 1, Together = 2 }

sealed class PulseTiming
{
    private readonly int columns, rows, maxLag;
    private readonly byte[][] history;
    private readonly PulsePattern[] patterns;
    private int current;

    public PulseTiming(PulseMap map, int targetFps) : this(map.Columns, map.Rows, targetFps) { }

    public PulseTiming(int columns, int rows, int targetFps)
    {
        this.columns = columns;
        this.rows = rows;
        // Allow about a sixth of a second per hop. At 24 fps the last two
        // hops fit in eight previous samples. No extra lookahead is needed.
        maxLag = (targetFps + 5) / 6;
        history = new byte[2 * maxLag + 1][];
        for (int i = 0; i < history.Length; i++)
            history[i] = new byte[columns * rows];
        patterns = new PulsePattern[columns * rows];
    }

    // One entry per cell. Zero means no confirmed rise at this sample.
    // The returned evidence belongs to this frame only, before any UI fade.
    public ReadOnlySpan<PulsePattern> Measure(ReadOnlySpan<int> durations)
    {
        if (durations.Length != patterns.Length)
            throw new ArgumentException("Expected one duration per pulse cell.", nameof(durations));

        current = (current + 1) % history.Length;
        byte[] now = history[current];
        Array.Clear(patterns);
        for (int i = 0; i < now.Length; i++)
            now[i] = checked((byte)durations[i]);

        for (int y = 0; y < rows; y++)
        for (int x = 0; x < columns; x++)
        {
            int cell = y * columns + x;
            if (now[cell] == 0)
                continue;

            if (x > 0 && y > 0)
                CheckSquare(now, cell);
            if (HasTrail(x, y, cell, now[cell]))
                patterns[cell] |= PulsePattern.Travel;
        }
        return patterns;
    }

    // A passing vertical edge can brighten a whole column at once. Require
    // agreement in both dimensions, including the return within one sample.
    private void CheckSquare(byte[] now, int cell)
    {
        int top = cell - columns;
        int low = Math.Min(Math.Min(now[cell], now[cell - 1]), Math.Min(now[top], now[top - 1]));
        int high = Math.Max(Math.Max(now[cell], now[cell - 1]), Math.Max(now[top], now[top - 1]));
        if (low == 0 || high - low > 1)
            return;

        patterns[cell] |= PulsePattern.Together;
        patterns[cell - 1] |= PulsePattern.Together;
        patterns[top] |= PulsePattern.Together;
        patterns[top - 1] |= PulsePattern.Together;
    }

    // Only the newest cell earns the travel mark. Both the rise and its
    // return must visit three consecutive cells in the same order.
    private bool HasTrail(int x, int y, int cell, int duration)
    {
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if ((dx == 0 && dy == 0) || (uint)(x + 2 * dx) >= columns || (uint)(y + 2 * dy) >= rows)
                continue;

            int step = dy * columns + dx;
            int middle = cell + step;
            int first = middle + step;
            for (int lag = 1; lag <= maxLag; lag++)
            {
                byte[] prior = Past(lag);
                int returnLag = ReturnGap(prior, middle, cell, lag, duration);
                if (returnLag <= 0)
                    continue;

                // Rounding a steady movement to whole frames can change the
                // interval between neighboring cells by one sample.
                for (int priorLag = Math.Max(1, lag - 1); priorLag <= Math.Min(maxLag, lag + 1); priorLag++)
                {
                    byte[] oldest = Past(lag + priorLag);
                    int priorReturnLag = ReturnGap(oldest, first, middle, priorLag, prior[middle]);
                    if (priorReturnLag > 0 && Math.Abs(priorReturnLag - returnLag) <= 1)
                        return true;
                }
            }
        }
        return false;
    }

    private static int ReturnGap(byte[] earlier, int from, int to, int riseGap, int laterDuration)
    {
        // A repeated simultaneous flash could supply every timestamp in a
        // false trail. Reject a hop if both cells fired at the earlier rise.
        int earlierDuration = earlier[from];
        if (earlierDuration == 0 || earlier[to] != 0 || Math.Abs(laterDuration - earlierDuration) > 1)
            return 0;

        // Both drops must follow the same order as the rises.
        return riseGap + laterDuration - earlierDuration;
    }

    private byte[] Past(int age) => history[(current - age + history.Length) % history.Length];
}
