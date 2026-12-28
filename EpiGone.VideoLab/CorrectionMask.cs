// One byte per pixel, in the same 0–255 channel units as the filtered picture.
sealed class CorrectionMask(Size size)
{
    private readonly byte[] levels = new byte[checked(size.Width * size.Height)];

    // Both frames have already passed through the shader and blend. Only the second
    // has adaptive damping. Measuring after rounding also covers the one-step path.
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
