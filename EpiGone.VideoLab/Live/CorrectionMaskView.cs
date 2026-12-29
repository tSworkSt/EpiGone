// The display palette is separate from the measured correction and the limiter's history.
sealed class CorrectionMaskView
{
    private readonly Size size;
    private readonly CorrectionMask mask;
    private MaskContours? contours;
    private readonly byte[] pixels;
    private readonly byte[] gray = new byte[256];

    public CorrectionMaskView(Size size, int brightness)
    {
        this.size = size;
        mask = new CorrectionMask(size);
        pixels = new byte[checked(size.Width * size.Height * 3)];
        int range = 255 * brightness / 100;
        int ceiling = Math.Min(56, range);
        // Use the same dim ceiling as the change map. Reserve black for zero correction.
        for (int i = 1; i < gray.Length; i++)
            gray[i] = (byte)Math.Min(ceiling, (i * ceiling + range - 1) / range);
    }

    public byte[] Render(byte[] target, byte[] damped, bool showContours = false)
    {
        ReadOnlySpan<byte> levels = mask.Measure(target, damped);
        for (int i = 0; i < levels.Length; i++)
        {
            int p = i * 3;
            pixels[p] = pixels[p + 1] = pixels[p + 2] = gray[levels[i]];
        }
        if (showContours)
        {
            contours ??= new MaskContours(size, gray[255]);
            contours.Draw(levels, pixels);
        }
        return pixels;
    }
}
