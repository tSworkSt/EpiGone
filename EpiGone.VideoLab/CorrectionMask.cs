// One byte per pixel, in the same 0–255 channel units as the filtered picture.
sealed class CorrectionMask(Size size)
{
    private readonly byte[] levels = new byte[checked(size.Width * size.Height)];

    // Compare the original full blend with the final picture after any
    // adaptive blending, grid damping and pulse correction. Measure after rounding.
    public ReadOnlySpan<byte> Measure(ReadOnlySpan<byte> target, ReadOnlySpan<byte> damped)
    {
        if (target.Length != levels.Length * 3 || damped.Length != target.Length)
            throw new ArgumentException("Expected two complete BGR frames.");

        for (int i = 0; i < levels.Length; i++)
        {
            int p = i * 3;
            int blue = Math.Abs(target[p] - damped[p]);
            int green = Math.Abs(target[p + 1] - damped[p + 1]);
            int red = Math.Abs(target[p + 2] - damped[p + 2]);
            levels[i] = (byte)Math.Max(red, Math.Max(green, blue));
        }
        return levels;
    }
}
