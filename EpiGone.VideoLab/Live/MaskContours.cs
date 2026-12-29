using System.Drawing.Drawing2D;

// The mask view and the optional limiter pass use the same cell size and curve geometry.
sealed class MaskContours
{
    internal readonly record struct Ink(int X, int Y, int Alpha);
    internal const float StrokeWidth = 1.25f;
    private readonly Size size;
    private readonly int step, stride, ceiling;
    private readonly byte[] active;
    private readonly Ink[][] patterns;

    public MaskContours(Size size, int ceiling)
    {
        this.size = size;
        this.ceiling = ceiling;
        // The empty border closes edge contours in the diagnostic view.
        step = CellSize(size);
        stride = (size.Width + step - 1) / step + 2;
        int rows = (size.Height + step - 1) / step;
        active = new byte[stride * (rows + 2)];
        patterns = BuildPatterns(step / 2);
    }

    // Keep the longer side at most 256 cells, with an even number of pixels per cell.
    internal static int CellSize(Size size) => 2 * Math.Max(2, (Math.Max(size.Width, size.Height) + 511) / 512);

    internal static int Code(int nw, int ne, int se, int sw) =>
        (nw > 0 ? 1 : 0) | (ne > 0 ? 2 : 0) | (se > 0 ? 4 : 0) | (sw > 0 ? 8 : 0);

    public void Draw(ReadOnlySpan<byte> levels, byte[] pixels)
    {
        // One corrected pixel is enough to keep a small detail in the outline.
        Array.Clear(active);
        for (int y = 0; y < size.Height; y++)
        {
            int cell = (y / step + 1) * stride + 1;
            for (int x = 0; x < size.Width; x += step, cell++)
            {
                int count = Math.Min(step, size.Width - x);
                if (active[cell] == 0 && levels.Slice(y * size.Width + x, count).ContainsAnyExcept((byte)0))
                    active[cell] = 1;
            }
        }

        // Marching squares. Each junction sees four cells, clockwise from the top left.
        for (int row = 0; row < active.Length / stride - 1; row++)
        for (int col = 0; col < stride - 1; col++)
        {
            int i = row * stride + col;
            int code = Code(active[i], active[i + 1], active[i + stride + 1], active[i + stride]);
            foreach (Ink ink in patterns[code])
            {
                // Project the outer boundary of a clipped cell onto the last visible pixel.
                int x = Math.Clamp(col * step + ink.X, 0, size.Width - 1);
                int y = Math.Clamp(row * step + ink.Y, 0, size.Height - 1);
                int p = (y * size.Width + x) * 3;
                int keep = 255 - ink.Alpha;
                pixels[p] = pixels[p + 1] = (byte)((pixels[p + 1] * keep + ceiling * ink.Alpha + 127) / 255);
                pixels[p + 2] = (byte)((pixels[p + 2] * keep + 127) / 255);
            }
        }
    }

    // Rasterize the 16 possible junctions once per capture, never once per frame.
    internal static Ink[][] BuildPatterns(int r)
    {
        Ink[][] result = new Ink[16][];
        using Bitmap stamp = new(2 * r + 1, 2 * r + 1);
        using Graphics g = Graphics.FromImage(stamp);
        using Pen pen = new(Color.White, StrokeWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.SmoothingMode = SmoothingMode.AntiAlias;
        PointF top = new(r, 0), right = new(2 * r, r), bottom = new(r, 2 * r), left = new(0, r);

        // A cubic quarter-circle approximation joins the straight segments tangentially.
        const float handle = 0.55228475f;
        PointF Control(PointF point) => new(point.X + (r - point.X) * handle, point.Y + (r - point.Y) * handle);
        void Turn(PointF a, PointF b) => g.DrawBezier(pen, a, Control(a), Control(b), b);

        for (int code = 0; code < result.Length; code++)
        {
            g.Clear(Color.Transparent);
            switch (code)
            {
                case 1 or 14: Turn(left, top); break;
                case 2 or 13: Turn(top, right); break;
                case 4 or 11: Turn(right, bottom); break;
                case 8 or 7: Turn(bottom, left); break;
                case 3 or 12: g.DrawLine(pen, left, right); break;
                case 6 or 9: g.DrawLine(pen, top, bottom); break;
                // Diagonally touching cells remain two regions.
                case 5: Turn(left, top); Turn(right, bottom); break;
                case 10: Turn(top, right); Turn(bottom, left); break;
            }

            List<Ink> ink = new();
            for (int y = 0; y < stamp.Height; y++)
            for (int x = 0; x < stamp.Width; x++)
            {
                byte alpha = stamp.GetPixel(x, y).A;
                if (alpha != 0)
                    ink.Add(new Ink(x - r, y - r, alpha));
            }
            result[code] = ink.ToArray();
        }
        return result;
    }
}
