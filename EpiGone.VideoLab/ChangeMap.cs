// Measurements stay independent of the diagnostic palette and any later correction rules.
readonly record struct SampleChange(double LuminanceDelta, double ColorDistance);

sealed class ChangeMap
{
    // One conversion per possible input value instead of three powers per pixel per frame.
    private static readonly double[] Linear = Enumerable.Range(0, 256)
        .Select(channel => Brightness.ToLinear((byte)channel)).ToArray();

    private readonly RegionColor[] previous;
    private readonly SampleChange[] changes;
    private bool initialized;

    public ChangeMap(Size size)
    {
        int count = checked(size.Width * size.Height);
        previous = new RegionColor[count];
        changes = new SampleChange[count];
    }

    // One map per capture session. The result is reused on the next call.
    public ReadOnlySpan<SampleChange> Measure(ReadOnlySpan<byte> bgr)
    {
        if (bgr.Length != changes.Length * 3)
            throw new ArgumentException("Expected one complete BGR frame.", nameof(bgr));

        for (int i = 0; i < changes.Length; i++)
        {
            int p = i * 3;
            RegionColor current = RegionColor.FromLinear(
                Linear[bgr[p + 2]], Linear[bgr[p + 1]], Linear[bgr[p]]);
            RegionColor before = previous[i];
            previous[i] = current;
            if (!initialized)
                continue;

            double delta = current.Luminance - before.Luminance;
            // Chromaticity ratios are unstable near black. Keep measuring brightness there.
            double distance = current.Luminance >= RegionColor.MinColorLight &&
                before.Luminance >= RegionColor.MinColorLight ? current.DistanceTo(before) : 0;
            changes[i] = new SampleChange(delta, distance);
        }

        initialized = true;
        return changes;
    }
}
