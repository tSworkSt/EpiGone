// Only the diagnostic view holds a fading trace. Each detector decision is independent.
sealed class PulseMapView
{
    private const int FadeMs = 400;
    private readonly Size size;
    private readonly PulseMap map;
    private readonly int ceiling;
    private readonly byte[] pixels;
    private readonly PulseMark[] trace;
    private readonly long[] markedAt;

    public PulseMapView(Size size, LiveSettings settings)
    {
        this.size = size;
        map = new PulseMap(size, settings.TargetFps, settings.LookaheadFrames());
        ceiling = Math.Min(56, 255 * settings.Brightness / 100);
        pixels = new byte[checked(size.Width * size.Height * 3)];
        trace = new PulseMark[map.RegionCount];
        markedAt = new long[trace.Length];
    }

    public byte[] Render(byte[] source)
    {
        ReadOnlySpan<PulseMark> marks = map.Measure(source);
        long now = Environment.TickCount64;
        int region = 0;
        int stride = size.Width * 3;
        for (int top = 0; top < size.Height; top += PulseMap.Cell)
        {
            // Draw one scanline, then repeat it for the rest of the tile row.
            Span<byte> line = pixels.AsSpan(top * stride, stride);
            for (int x = 0; x < size.Width; x += PulseMap.Cell, region++)
            {
                if (marks[region] != PulseMark.None)
                {
                    trace[region] = marks[region];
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

    private static void Paint(Span<byte> row, PulseMark mark, byte level)
    {
        if (level == 0 || mark == PulseMark.None)
        {
            row.Clear();
            return;
        }
        byte blue = mark == PulseMark.Sustained ? level : (byte)0;
        byte green = mark == PulseMark.Candidate ? (byte)(level * 2 / 3) : (byte)(blue / 3);
        byte red = mark == PulseMark.Sustained ? (byte)0 : level;
        for (int p = 0; p < row.Length; p += 3)
            (row[p], row[p + 1], row[p + 2]) = (blue, green, red);
    }
}
