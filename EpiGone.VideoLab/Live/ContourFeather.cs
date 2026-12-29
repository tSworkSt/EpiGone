using Ink = MaskContours.Ink;

// Trace changes that cannot finish in one step. The diagnostic view separately
// traces the final correction, including any neighbors slowed by this pass.
sealed class ContourFeather
{
    private readonly Size size;
    private readonly int step, columns, rows;
    private readonly int[] reductions, limits;
    private readonly Ink[][] patterns;

    public ContourFeather(Size size, int radius)
    {
        this.size = size;
        step = MaskContours.CellSize(size);
        columns = (size.Width + step - 1) / step;
        rows = (size.Height + step - 1) / step;
        reductions = new int[columns * rows];
        limits = new int[checked(size.Width * size.Height)];
        patterns = MaskContours.BuildPatterns(step / 2);
        for (int i = 0; i < patterns.Length; i++)
            patterns[i] = Soften(patterns[i], step / 2, radius);
    }

    public int LimitAt(int pixel) => limits[pixel];

    public void Measure(byte[] target, byte[] displayed, int[] gain)
    {
        int full = gain[0];
        Parallel.For(0, rows, row =>
        {
            int y = row * step;
            for (int col = 0; col < columns; col++)
            {
                int x = col * step;
                Rectangle cell = new(x, y, Math.Min(step, size.Width - x), Math.Min(step, size.Height - y));
                int peak = AdaptiveDamping.PeakDifference(target, displayed, size.Width, cell);
                reductions[row * columns + col] = full - gain[peak];
            }
        });

        Array.Fill(limits, full);
        // Repeat edge cells so the outside of the frame never creates a false boundary.
        for (int row = 0; row <= rows; row++)
        {
            int top = Math.Max(0, row - 1) * columns;
            int bottom = Math.Min(row, rows - 1) * columns;
            for (int col = 0; col <= columns; col++)
            {
                int left = Math.Max(0, col - 1), right = Math.Min(col, columns - 1);
                int nw = reductions[top + left], ne = reductions[top + right];
                int sw = reductions[bottom + left], se = reductions[bottom + right];
                int code = MaskContours.Code(nw, ne, se, sw);
                if (code is 0 or 15)
                    continue;

                int strength = Math.Max(Math.Max(nw, ne), Math.Max(sw, se));
                foreach (Ink ink in patterns[code])
                {
                    int x = col * step + ink.X, y = row * step + ink.Y;
                    if ((uint)x >= size.Width || (uint)y >= size.Height)
                        continue;
                    int pixel = y * size.Width + x;
                    // Overlapping stamps contribute once, independent of traversal order.
                    limits[pixel] = Math.Min(limits[pixel], full - strength * ink.Alpha / 255);
                }
            }
        }
    }

    // Expand each cached stroke into a smoothstep ramp once, never during frame processing.
    private static Ink[] Soften(Ink[] stroke, int halfCell, int radius)
    {
        List<Ink> ramp = new();
        int reach = halfCell + radius + 1;
        for (int y = -reach; y < reach; y++)
        for (int x = -reach; x < reach; x++)
        {
            double weight = 0;
            foreach (Ink ink in stroke)
            {
                // Sample pixel centers on both sides of the line between cells.
                double dx = x + 0.5 - ink.X, dy = y + 0.5 - ink.Y;
                double distance = Math.Sqrt(dx * dx + dy * dy) - MaskContours.StrokeWidth / 2;
                weight = Math.Max(weight, ink.Alpha * DampingFeather.Falloff(distance, radius));
            }
            int alpha = (int)Math.Round(weight);
            if (alpha > 0)
                ramp.Add(new Ink(x, y, alpha));
        }
        return ramp.ToArray();
    }
}
