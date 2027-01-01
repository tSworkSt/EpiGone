using System.Drawing;
using System.Runtime.CompilerServices;

// CIE 1976 u' and v' describe color separately from linear luminance.
readonly record struct RegionColor(double Luminance, double U, double V)
{
    public const double MinColorLight = 0.02;

    public double DistanceTo(RegionColor other)
    {
        double du = U - other.U;
        double dv = V - other.V;
        return Math.Sqrt(du * du + dv * dv);
    }

    public static RegionColor Measure(Bitmap image, Rectangle area)
    {
        double r = 0, g = 0, b = 0;
        for (int y = area.Top; y < area.Bottom; y++)
        {
            for (int x = area.Left; x < area.Right; x++)
            {
                Color pixel = image.GetPixel(x, y);
                r += Brightness.ToLinear(pixel.R);
                g += Brightness.ToLinear(pixel.G);
                b += Brightness.ToLinear(pixel.B);
            }
        }

        return FromLinear(r, g, b, area.Width * area.Height);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double LinearLuminance(double r, double g, double b) =>
        0.2126729 * r + 0.7151522 * g + 0.0721750 * b;

    // A single sample or a sum of linear samples. The count cancels out in the two ratios.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RegionColor FromLinear(double r, double g, double b, int count = 1)
    {
        double X = 0.4124564 * r + 0.3575761 * g + 0.1804375 * b;
        double Y = LinearLuminance(r, g, b);
        double Z = 0.0193339 * r + 0.1191920 * g + 0.9503041 * b;
        double denominator = X + 15 * Y + 3 * Z;
        if (denominator == 0)
            return default;

        return new RegionColor(Y / count, 4 * X / denominator, 9 * Y / denominator);
    }
}
