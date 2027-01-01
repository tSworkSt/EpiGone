static class Brightness
{
    // Convert an encoded sRGB channel to linear light before averaging.
    public static double ToLinear(byte channel)
    {
        double value = channel / 255.0;

        if (value <= 0.04045)
            return value / 12.92;

        return Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
