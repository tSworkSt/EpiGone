// Quadtree leaves partition the image. Only the measurements overlap.
sealed class AdaptiveGrid(Size size, int firstY = 0, int endY = int.MaxValue)
{
    public const int RootSize = 64;
    public const int MinSize = 8;
    private const int Border = 2;
    private const int HoldMs = 300;
    private const double LightPeak = 0.08, ColorPeak = 0.09;
    private readonly List<Rectangle> leaves = new();
    private readonly Dictionary<Rectangle, long> splitUntil = new();

    // Reuse storage between frames. The caller consumes the leaves before the next update.
    public IReadOnlyList<Rectangle> Update(ReadOnlySpan<SampleChange> changes, long nowMs)
    {
        if (changes.Length != size.Width * size.Height)
            throw new ArgumentException("Expected one complete change map.", nameof(changes));

        leaves.Clear();
        // A worker can own a band of whole roots while still sampling across its boundaries.
        for (int y = firstY; y < Math.Min(endY, size.Height); y += RootSize)
            for (int x = 0; x < size.Width; x += RootSize)
                Visit(changes, x, y, RootSize, nowMs);
        return leaves;
    }

    private void Visit(ReadOnlySpan<SampleChange> changes, int x, int y, int side, long nowMs)
    {
        if (x >= size.Width || y >= size.Height)
            return;

        // Keep square coordinates for subdivision even when the image ends inside this tile.
        Rectangle tile = new(x, y, side, side);
        if (side > MinSize && ShouldSplit(changes, tile, nowMs))
        {
            int half = side / 2;
            Visit(changes, x,        y,        half, nowMs);
            Visit(changes, x + half, y,        half, nowMs);
            Visit(changes, x,        y + half, half, nowMs);
            Visit(changes, x + half, y + half, half, nowMs);
            return;
        }

        leaves.Add(new Rectangle(x, y, Math.Min(side, size.Width - x), Math.Min(side, size.Height - y)));
    }

    private bool ShouldSplit(ReadOnlySpan<SampleChange> changes, Rectangle tile, long nowMs)
    {
        // Look a little past every edge so neighboring branches notice the same small feature.
        Rectangle area = Rectangle.Inflate(tile, Border, Border);
        area.Intersect(new Rectangle(Point.Empty, size));
        Spread light = new();
        Spread color = new();
        for (int y = area.Top; y < area.Bottom; y++)
        {
            int start = y * size.Width + area.Left;
            foreach (SampleChange sample in changes.Slice(start, area.Width))
            {
                light.Add(sample.LuminanceDelta);
                color.Add(sample.ColorDistance);
            }
            // No final mean can be within one peak threshold of both extremes.
            // A tile that already must split needs no more samples.
            if (light.ExceedsRange(LightPeak) || color.ExceedsRange(ColorPeak))
            {
                splitUntil[tile] = nowMs + HoldMs;
                return true;
            }
        }

        // Experimental subdivision thresholds, independent of the diagnostic palette.
        int count = area.Width * area.Height;
        if (light.IsMixed(count, 0.02, LightPeak) || color.IsMixed(count, 0.03, ColorPeak))
        {
            splitUntil[tile] = nowMs + HoldMs;
            return true;
        }

        // Keep the grid readable while the corresponding mark fades.
        return splitUntil.TryGetValue(tile, out long end) && nowMs < end;
    }

    private struct Spread
    {
        private double sum, squares;
        private double low = double.PositiveInfinity, high = double.NegativeInfinity;

        public Spread() { }

        public void Add(double value)
        {
            sum += value;
            squares += value * value;
            // ChangeMap emits finite values, so plain comparisons suffice.
            low = value < low ? value : low;
            high = value > high ? value : high;
        }

        public readonly bool ExceedsRange(double peak) => high - low > 2 * peak + 1e-12;

        public readonly bool IsMixed(int count, double deviation, double peak)
        {
            double mean = sum / count;
            double variance = squares / count - mean * mean;
            // A tiny outlier can disappear in the variance of a large tile.
            return variance >= deviation * deviation || high - mean >= peak || mean - low >= peak;
        }
    }
}
