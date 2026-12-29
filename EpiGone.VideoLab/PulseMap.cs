enum PulseMark : byte { None, Candidate, Pulse, Sustained }

// Keep fixed regions aligned across time. The ring stores one luminance per region,
// never a copy of the desktop or the colored diagnostic.
sealed class PulseMap
{
    public const int Cell = 16;
    public const int MaxPulseMs = 350;
    private const double Threshold = 0.15;
    private static readonly ParallelOptions Workers = new()
    {
        MaxDegreeOfParallelism = Math.Min(6, Environment.ProcessorCount)
    };
    private readonly Size size;
    private readonly double[] linear = new double[256];
    private readonly double[][] window;
    private readonly PulseMark[] marks;
    private readonly int[] pulseFrames;
    private readonly int searchFrames;
    private readonly bool fullWindow;
    private int next, filled;

    public int RegionCount => marks.Length;
    public int Columns { get; }
    public int Rows { get; }
    // Number of frames from the rise up to, but excluding, its qualifying drop.
    public ReadOnlySpan<int> PulseFrames => pulseFrames;

    public PulseMap(Size size, int targetFps, int lookaheadFrames, int? delayFrames = null)
    {
        this.size = size;
        Columns = (size.Width + Cell - 1) / Cell;
        Rows = (size.Height + Cell - 1) / Cell;
        marks = new PulseMark[Columns * Rows];
        pulseFrames = new int[marks.Length];
        for (int i = 0; i < linear.Length; i++)
            linear[i] = Brightness.ToLinear((byte)i);

        // Use the same frame clock as the live blend. A sample just beyond the
        // deadline can complete our observation, but cannot count as a return.
        searchFrames = Math.Min(lookaheadFrames, MaxPulseMs * targetFps / 1000);
        fullWindow = lookaheadFrames * 1000 >= MaxPulseMs * targetFps;
        // A wider smoothing radius delays the result, without widening the search.
        int delay = delayFrames ?? lookaheadFrames;
        if (delay < lookaheadFrames)
            throw new ArgumentOutOfRangeException(nameof(delayFrames));
        window = new double[delay + 2][]; // previous, current, then future frames
        for (int i = 0; i < window.Length; i++)
            window[i] = new double[marks.Length];
    }

    // The returned marks belong to the delayed frame and are reused on the next call.
    public ReadOnlySpan<PulseMark> Measure(ReadOnlyMemory<byte> bgr)
    {
        if (bgr.Length != size.Width * size.Height * 3)
            throw new ArgumentException("Expected one complete BGR frame.", nameof(bgr));

        // Each worker reads its own span. Finish every row before advancing the ring.
        double[] levels = window[next];
        ForEachRow(row => MeasureRow(bgr.Span, levels, row));
        next = (next + 1) % window.Length;
        if (filled < window.Length)
            filled++;
        if (filled < window.Length)
            return marks;

        // After writing, the next slot to overwrite is the oldest sample.
        double[] before = window[next];
        int current = (next + 1) % window.Length;
        for (int region = 0; region < marks.Length; region++)
        {
            double peak = window[current][region];
            bool rise = peak - before[region] > Threshold;
            pulseFrames[region] = rise ? FindReturn(current, region, peak, searchFrames) : 0;
            marks[region] = !rise ? PulseMark.None :
                pulseFrames[region] > 0 ? PulseMark.Pulse :
                fullWindow ? PulseMark.Sustained : PulseMark.Candidate;
        }
        return marks;
    }

    // A centered blend can brighten before a rise. Use samples already buffered
    // for smoothing, but give each rise only the selected time to return.
    public int UpcomingPulseFrames(int region, int radius)
    {
        if (filled < window.Length)
            return 0;

        int current = (next + 1) % window.Length;
        int buffered = window.Length - 2;
        int last = Math.Min(radius, buffered - 1);
        for (int lead = 1; lead <= last; lead++)
        {
            int future = (current + 1) % window.Length;
            double peak = window[future][region];
            if (peak - window[current][region] > Threshold)
            {
                int available = Math.Min(searchFrames, buffered - lead);
                int duration = FindReturn(future, region, peak, available);
                if (duration > 0)
                    return lead + duration;
            }
            current = future;
        }
        return 0;
    }

    private int FindReturn(int current, int region, double peak, int available)
    {
        for (int offset = 1; offset <= available; offset++)
        {
            double later = window[(current + offset) % window.Length][region];
            if (peak - later > Threshold)
                return offset;
        }
        return 0;
    }

    // Both measurement and correction own whole cell rows, including clipped edges.
    internal void ForEachRow(Action<int> work)
    {
        if (Rows < 2 || RegionCount < 1024 || Workers.MaxDegreeOfParallelism == 1)
        {
            for (int row = 0; row < Rows; row++)
                work(row);
            return;
        }
        Parallel.For(0, Rows, Workers, work);
    }

    private void MeasureRow(ReadOnlySpan<byte> bgr, double[] levels, int row)
    {
        int top = row * Cell;
        int region = row * Columns;
        for (int left = 0; left < size.Width; left += Cell)
        {
            int width = Math.Min(Cell, size.Width - left);
            int height = Math.Min(Cell, size.Height - top);
            double r = 0, g = 0, b = 0;
            for (int y = top; y < top + height; y++)
            {
                int start = (y * size.Width + left) * 3;
                for (int p = start; p < start + width * 3; p += 3)
                {
                    b += linear[bgr[p]];
                    g += linear[bgr[p + 1]];
                    r += linear[bgr[p + 2]];
                }
            }
            levels[region++] = RegionColor.FromLinear(r, g, b, width * height).Luminance;
        }
    }
}
