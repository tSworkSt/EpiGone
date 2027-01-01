// The fading trace is display-only. Timing comparisons use fresh detector events.
sealed class PulseMapView
{
    private const int FadeMs = 400;
    private readonly Size size;
    private readonly PulseMap map;
    private readonly PulseTiming? timing;
    private readonly int ceiling;
    private readonly byte[] pixels;
    private readonly Color[] trace;
    private readonly long[] markedAt;

    public PulseMapView(Size size, LiveSettings settings, bool spatial = false)
    {
        this.size = size;
        map = new PulseMap(size, settings.TargetFps, settings.LookaheadFrames());
        if (spatial)
            timing = new PulseTiming(map, settings.TargetFps);
        ceiling = Math.Min(56, 255 * settings.Brightness / 100);
        pixels = new byte[checked(size.Width * size.Height * 3)];
        trace = new Color[map.RegionCount];
        markedAt = new long[trace.Length];
    }

    public byte[] Render(byte[] source)
    {
        ReadOnlySpan<PulseMark> marks = map.Measure(source);
        ReadOnlySpan<PulsePattern> patterns = timing == null ? default : timing.Measure(map.PulseFrames);
        long now = Environment.TickCount64;
        int region = 0;
        int stride = size.Width * 3;
        for (int top = 0; top < size.Height; top += PulseMap.Cell)
        {
            // Draw one scanline, then repeat it for the rest of the tile row.
            Span<byte> line = pixels.AsSpan(top * stride, stride);
            for (int x = 0; x < size.Width; x += PulseMap.Cell, region++)
            {
                PulseMark mark = marks[region];
                if (timing == null ? mark != PulseMark.None : mark == PulseMark.Pulse)
                {
                    trace[region] = timing == null ? PulseColor(mark) : PatternColor(patterns[region]);
                    markedAt[region] = now;
                }
                long remaining = Math.Max(0, FadeMs - (now - markedAt[region]));
                byte level = (byte)(ceiling * remaining / FadeMs);
                int width = Math.Min(PulseMap.Cell, size.Width - x);
                Paint(line.Slice(x * 3, width * 3), trace[region], level);
            }
            for (int y = top + 1; y < Math.Min(top + PulseMap.Cell, size.Height); y++)
                line.CopyTo(pixels.AsSpan(y * stride, stride));
        }
        return pixels;
    }

    private static Color PulseColor(PulseMark mark) => mark switch
    {
        PulseMark.Candidate => Color.FromArgb(255, 170, 0),
        PulseMark.Sustained => Color.FromArgb(0, 85, 255),
        _ => Color.Red
    };

    internal static Color PatternColor(PulsePattern pattern) => pattern switch
    {
        PulsePattern.Travel => Color.FromArgb(0, 220, 255),
        PulsePattern.Together => Color.FromArgb(255, 170, 0),
        PulsePattern.Travel | PulsePattern.Together => Color.FromArgb(220, 88, 255),
        _ => Color.Gray
    };

    private static void Paint(Span<byte> row, Color ink, byte level)
    {
        if (level == 0 || ink.IsEmpty)
        {
            row.Clear();
            return;
        }
        byte blue = (byte)(level * ink.B / 255);
        byte green = (byte)(level * ink.G / 255);
        byte red = (byte)(level * ink.R / 255);
        for (int p = 0; p < row.Length; p += 3)
            (row[p], row[p + 1], row[p + 2]) = (blue, green, red);
    }
}
