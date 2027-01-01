// Draw on a copy of the filtered picture. The grid and pulse filter may both
// reuse their last output as history on the next frame.
sealed class PulseOverlay
{
    private const int Arm = 5, Thickness = 2;
    private readonly Size size;
    private readonly int columns;
    private readonly PulseTiming timing;
    private readonly PulsePattern[] active;
    private readonly byte[] remaining;
    private readonly Color[] palette = new Color[4];

    public PulseOverlay(Size size, LiveSettings settings)
    {
        this.size = size;
        columns = PulseMap.Cells(size.Width);
        int rows = PulseMap.Cells(size.Height);
        timing = new PulseTiming(columns, rows, settings.TargetFps);
        active = new PulsePattern[columns * rows];
        remaining = new byte[active.Length];

        int ceiling = Math.Min(56, 255 * settings.Brightness / 100);
        for (int i = 0; i < palette.Length; i++)
        {
            Color ink = PulseMapView.PatternColor((PulsePattern)i);
            palette[i] = Color.FromArgb(ink.R * ceiling / 255, ink.G * ceiling / 255, ink.B * ceiling / 255);
        }
    }

    public byte[] Render(byte[] picture, byte[] scratch, ReadOnlySpan<int> durations, bool togetherOnly)
    {
        ReadOnlySpan<PulsePattern> patterns = timing.Measure(durations);
        bool copied = false;
        for (int cell = 0; cell < remaining.Length; cell++)
        {
            // Show the most recent event from its rise until its measured drop.
            // A fixed fading trace could linger over a different moving object.
            if (durations[cell] > 0)
            {
                active[cell] = patterns[cell];
                remaining[cell] = (byte)durations[cell];
            }
            if (remaining[cell] == 0)
                continue;
            remaining[cell]--;
            PulsePattern pattern = active[cell];
            if (togetherOnly && (pattern & PulsePattern.Together) == 0)
                continue;

            if (!copied)
            {
                picture.CopyTo(scratch, 0);
                copied = true;
            }
            int left = cell % columns * PulseMap.Cell;
            int top = cell / columns * PulseMap.Cell;
            int right = Math.Min(left + PulseMap.Cell, size.Width) - 1;
            int bottom = Math.Min(top + PulseMap.Cell, size.Height) - 1;
            Color ink = palette[(int)pattern];
            // Opposite corners leave the center of the underlying object visible.
            for (int dy = 0; dy < Arm && dy <= bottom - top; dy++)
            {
                int length = dy < Thickness ? Arm : Thickness;
                for (int dx = 0; dx < length && dx <= right - left; dx++)
                {
                    Tint(picture, scratch, (top + dy) * size.Width + left + dx, ink);
                    Tint(picture, scratch, (bottom - dy) * size.Width + right - dx, ink);
                }
            }
        }
        return copied ? scratch : picture;
    }

    private static void Tint(byte[] picture, byte[] scratch, int pixel, Color ink)
    {
        int p = pixel * 3;
        scratch[p] = (byte)((picture[p] + 3 * ink.B) / 4);
        scratch[p + 1] = (byte)((picture[p + 1] + 3 * ink.G) / 4);
        scratch[p + 2] = (byte)((picture[p + 2] + 3 * ink.R) / 4);
    }
}
