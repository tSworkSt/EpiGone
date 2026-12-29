// Smooth the fraction of a requested change that can pass. Never mix neighboring colors.
sealed class DampingFeather
{
    private const int Cell = AdaptiveGrid.MinSize;
    private const int Half = Cell / 2;
    private const int Full = 1 << 16;
    private readonly Size size;
    private readonly int stride;
    private readonly byte[] peaks;
    private readonly int[] gain = new int[256];
    private readonly double[] influence = new double[Cell];
    private readonly ContourFeather? contours;

    public DampingFeather(Size size, int maxStep, int radius, bool bezier)
    {
        this.size = size;
        // A one-cell border of zero peaks means no extra damping beyond the image.
        stride = (size.Width + Cell - 1) / Cell + 2;
        int rows = (size.Height + Cell - 1) / Cell;
        peaks = new byte[stride * (rows + 2)];

        // Round the allowed fraction down. 16 fractional bits preserve the original
        // rounded-up byte step for every 8-bit delta when there is no stronger neighbor.
        for (int peak = 0; peak < gain.Length; peak++)
            gain[peak] = peak <= maxStep ? Full : Full * maxStep / peak;

        for (int i = 0; i < Cell; i++)
        {
            double distance = Math.Min(i, Cell - 1 - i) + 0.5;
            influence[i] = Falloff(distance, radius);
        }
        if (bezier)
            contours = new ContourFeather(size, radius);
    }

    internal static double Falloff(double distance, int radius)
    {
        double t = Math.Clamp(distance / radius, 0, 1);
        return 1 - t * t * (3 - 2 * t);
    }

    // All quadtree leaves align to the smallest cell. Repeating a large leaf's peak
    // lets the same lookup work on both sides of a large-to-small tile boundary.
    public void SetPeak(Rectangle tile, int peak)
    {
        int count = (tile.Width + Cell - 1) / Cell;
        for (int y = tile.Top; y < tile.Bottom; y += Cell)
        {
            int start = (y / Cell + 1) * stride + tile.Left / Cell + 1;
            peaks.AsSpan(start, count).Fill((byte)peak);
        }
    }

    public void Apply(byte[] target, byte[] displayed)
    {
        // Read the previous picture before any worker starts advancing it.
        contours?.Measure(target, displayed, gain);
        Parallel.For(0, (size.Height + Cell - 1) / Cell, row =>
        {
            for (int x = 0; x < size.Width; x += Cell)
            {
                int cell = (row + 1) * stride + x / Cell + 1;
                if (peaks[cell] != 0)
                    AdvanceCell(target, displayed, x, row * Cell, cell);
            }
        });
    }

    private void AdvanceCell(byte[] target, byte[] displayed, int left, int top, int cell)
    {
        int local = gain[peaks[cell]];
        int height = Math.Min(Cell, size.Height - top);
        int width = Math.Min(Cell, size.Width - left);
        for (int y = 0; y < height; y++)
        {
            int vertical = cell + (y < Half ? -stride : stride);
            int edgeY = Math.Min(local, gain[peaks[vertical]]);
            double center = Blend(local, edgeY, influence[y]);
            int pixel = (top + y) * size.Width + left;
            int p = pixel * 3;
            for (int x = 0; x < width; x++)
            {
                // At a shared edge or corner the strongest damping wins (smallest gain).
                int side = x < Half ? -1 : 1;
                int edgeX = Math.Min(local, gain[peaks[cell + side]]);
                int corner = Math.Min(Math.Min(edgeX, edgeY), gain[peaks[vertical + side]]);
                double edge = Blend(edgeX, corner, influence[y]);
                int allowed = (int)Blend(center, edge, influence[x]);
                if (contours != null)
                    allowed = Math.Min(allowed, contours.LimitAt(pixel + x));
                for (int c = 0; c < 3; c++, p++)
                {
                    int delta = target[p] - displayed[p];
                    int step = (Math.Abs(delta) * allowed + Full - 1) / Full;
                    displayed[p] = (byte)(displayed[p] + Math.Sign(delta) * step);
                }
            }
        }
    }

    private static double Blend(double from, double to, double weight) => from + (to - from) * weight;
}
