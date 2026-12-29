// One instance per live capture. The shader and frame blend have already run.
sealed class AdaptiveDamping
{
    private readonly int width, maxStep;
    private readonly ChangeMap? map;
    private readonly AdaptiveGrid[] bands;
    private readonly DampingFeather? feather;
    private readonly byte[] displayed;
    private bool initialized;

    public AdaptiveDamping(Size size, LiveSettings settings)
    {
        width = size.Width;
        displayed = new byte[checked(width * size.Height * 3)];
        maxStep = settings.DampingStep();
        if (maxStep == 1)
        {
            bands = [];
            return;
        }

        map = new ChangeMap(size, settings.Brightness);
        if (settings.FeatherPixels > 0)
            feather = new DampingFeather(size, maxStep, settings.FeatherPixels, settings.BezierFeather);
        bands = new AdaptiveGrid[(size.Height + AdaptiveGrid.RootSize - 1) / AdaptiveGrid.RootSize];
        for (int i = 0; i < bands.Length; i++)
        {
            int top = i * AdaptiveGrid.RootSize;
            bands[i] = new AdaptiveGrid(size, top, top + AdaptiveGrid.RootSize);
        }
    }

    public byte[] Apply(byte[] target)
    {
        if (target.Length != displayed.Length)
            throw new ArgumentException("Expected one complete BGR frame.", nameof(target));

        // Measure consecutive inputs before limiting, so our own corrections cannot trigger splits.
        ReadOnlyMemory<SampleChange> changes = map?.Measure(target) ?? default;
        if (!initialized)
        {
            target.CopyTo(displayed, 0);
            initialized = true;
            return displayed;
        }

        if (maxStep == 1)
        {
            // For any nonzero delta, rounding |delta| / peak up always gives one.
            // The tile boundaries therefore cannot change the result at this setting.
            for (int p = 0; p < displayed.Length; p++)
                displayed[p] = (byte)(displayed[p] + Math.Sign(target[p] - displayed[p]));
            return displayed;
        }

        long now = Environment.TickCount64;
        Parallel.For(0, bands.Length, band =>
        {
            IReadOnlyList<Rectangle> tiles = bands[band].Update(changes.Span, now);
            for (int i = 0; i < tiles.Count; i++)
            {
                Rectangle tile = tiles[i];
                int peak = PeakDifference(target, displayed, width, tile);
                if (feather == null)
                    Advance(target, tile, peak);
                else
                    feather.SetPeak(tile, peak);
            }
        });

        // Wait for every band to finish measuring before reading neighboring peaks.
        feather?.Apply(target, displayed);
        return displayed;
    }

    internal static int PeakDifference(ReadOnlySpan<byte> target, ReadOnlySpan<byte> displayed, int width, Rectangle tile)
    {
        // Compare with the last output, including any distance left from a previous step.
        int peak = 0;
        for (int y = tile.Top; y < tile.Bottom; y++)
        {
            int start = (y * width + tile.Left) * 3;
            int end = start + tile.Width * 3;
            for (int p = start; p < end; p++)
                peak = Math.Max(peak, Math.Abs(target[p] - displayed[p]));
        }
        return peak;
    }

    private void Advance(ReadOnlySpan<byte> target, Rectangle tile, int peak)
    {
        if (peak == 0)
            return;

        for (int y = tile.Top; y < tile.Bottom; y++)
        {
            int start = (y * width + tile.Left) * 3;
            if (peak <= maxStep)
            {
                target.Slice(start, tile.Width * 3).CopyTo(displayed.AsSpan(start));
                continue;
            }

            // Share one fraction across the tile's BGR channels. Round toward the target
            // so even a one-level difference can catch up beside a large change.
            int end = start + tile.Width * 3;
            for (int p = start; p < end; p++)
            {
                int delta = target[p] - displayed[p];
                int step = (Math.Abs(delta) * maxStep + peak - 1) / peak;
                displayed[p] = (byte)(displayed[p] + Math.Sign(delta) * step);
            }
        }
    }
}
