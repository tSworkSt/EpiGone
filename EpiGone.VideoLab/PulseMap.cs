enum PulseMark : byte { None, Candidate, Pulse, Sustained }

// The detector uses full-precision cell averages. Only live correction also
// requests a byte of linear luminance per pixel to localize confirmed pulses.
sealed class PulseMap
{
    public const int Cell = 16;
    public const int MaxPulseMs = 350;
    internal const double Threshold = 0.15;
    private static readonly ParallelOptions Workers = new()
    {
        MaxDegreeOfParallelism = Math.Min(6, Environment.ProcessorCount)
    };
    private readonly Size size;
    private readonly double[] linear = new double[256];
    private readonly double[][] window;
    private readonly byte[][]? pixels;
    private readonly PulseMark[] marks;
    private readonly int[] pulseFrames;
    private readonly int searchFrames;
    private readonly bool fullWindow;
    private int next, filled;

    public int RegionCount => marks.Length;
    public int Columns { get; }
    public int Rows { get; }
    internal static int Cells(int length) => (length + Cell - 1) / Cell;
    // Number of frames from the rise up to, but excluding, its qualifying drop.
    public ReadOnlySpan<int> PulseFrames => pulseFrames;

    public PulseMap(Size size, int targetFps, int lookaheadFrames, int? delayFrames = null,
        bool trackPixels = false)
    {
        this.size = size;
        Columns = Cells(size.Width);
        Rows = Cells(size.Height);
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
        if (trackPixels)
            pixels = new byte[window.Length][];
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
        byte[]? plane = pixels == null ? null : pixels[next] ??= new byte[checked(size.Width * size.Height)];
        ForEachRow(row => MeasureRow(bgr.Span, levels, plane, row));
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

    // Lead is relative to the delayed picture. The same rise can become visible
    // inside the smoothing window before its center reaches the screen.
    internal int PulseDuration(int region, int lead)
    {
        if (lead == 0)
            return pulseFrames[region];
        int available = window.Length - 2 - lead;
        if (filled < window.Length || available <= 0)
            return 0;

        int before = (next + lead) % window.Length;
        int rise = (before + 1) % window.Length;
        double peak = window[rise][region];
        return peak - window[before][region] > Threshold
            ? FindReturn(rise, region, peak, Math.Min(searchFrames, available)) : 0;
    }

    // Only read while the current observation is complete and before the next write.
    internal ReadOnlySpan<byte> PixelLevels(int offset)
    {
        if (pixels == null)
            throw new InvalidOperationException("The diagnostic pulse map stores only cell averages.");
        return pixels[(next + 1 + offset) % window.Length];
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

    private void MeasureRow(ReadOnlySpan<byte> bgr, double[] levels, byte[]? plane, int row)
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
                int pixel = y * size.Width + left;
                int start = pixel * 3;
                for (int p = start; p < start + width * 3; p += 3)
                {
                    double blue = linear[bgr[p]], green = linear[bgr[p + 1]], red = linear[bgr[p + 2]];
                    b += blue;
                    g += green;
                    r += red;
                    if (plane != null)
                        plane[pixel++] = (byte)(255 * RegionColor.LinearLuminance(red, green, blue) + 0.5);
                }
            }
            levels[region++] = RegionColor.FromLinear(r, g, b, width * height).Luminance;
        }
    }
}
