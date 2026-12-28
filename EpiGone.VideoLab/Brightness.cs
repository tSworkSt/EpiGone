using System.Drawing;

record Frame(int TimeMs, double[] Luminance);

static class Brightness
{
    public static readonly string[] Regions = ["Top left", "Top right", "Bottom left", "Bottom right"];

    public static Frame Measure(int timeMs, Bitmap image)
    {
        int w = image.Width / 2;
        int h = image.Height / 2;

        // VideoReader always gives us an even-sized bitmap. The order matches Regions.
        double[] levels =
        [
            MeanLuminance(image, new Rectangle(0, 0, w, h)),
            MeanLuminance(image, new Rectangle(w, 0, w, h)),
            MeanLuminance(image, new Rectangle(0, h, w, h)),
            MeanLuminance(image, new Rectangle(w, h, w, h))
        ];

        return new Frame(timeMs, levels);
    }

    public static double ToLinear(byte channel)
    {
        double value = channel / 255.0;

        if (value <= 0.04045)
            return value / 12.92;

        return Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    public static double GetLuminance(Color pixel) =>
        0.2126 * ToLinear(pixel.R) +
        0.7152 * ToLinear(pixel.G) +
        0.0722 * ToLinear(pixel.B);

    static double MeanLuminance(Bitmap image, Rectangle area)
    {
        double sum = 0;

        for (int y = area.Top; y < area.Bottom; y++)
        {
            for (int x = area.Left; x < area.Right; x++)
            {
                sum += GetLuminance(image.GetPixel(x, y));
            }
        }

        return sum / (area.Width * area.Height);
    }
}
