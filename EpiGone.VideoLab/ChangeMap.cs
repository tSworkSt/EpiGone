// Measurements stay independent of the diagnostic palette and any later correction rules.
readonly record struct SampleChange(double LuminanceDelta, double ColorDistance);

sealed class ChangeMap
{
    // One conversion per possible input value instead of three powers per pixel per frame.
    private readonly double[] linear = new double[256];
    private readonly RegionColor[] previous;
    private readonly SampleChange[] changes;
    private bool initialized;

    public ChangeMap(Size size, int brightnessPercent = 100)
    {
        // The shader scales encoded brightness. Undo that scale for analysis only.
        // The raw diagnostic view uses 100%, so its samples are unchanged.
        for (int channel = 0; channel < linear.Length; channel++)
        {
            double normalized = Math.Min(255, channel * 100.0 / brightnessPercent);
            linear[channel] = Brightness.ToLinear((byte)Math.Round(normalized));
        }

        int count = checked(size.Width * size.Height);
        previous = new RegionColor[count];
        changes = new SampleChange[count];
    }

    // One map per capture session. The result is reused on the next call.
    public ReadOnlyMemory<SampleChange> Measure(byte[] bgr)
    {
        if (bgr.Length != changes.Length * 3)
            throw new ArgumentException("Expected one complete BGR frame.", nameof(bgr));

        // Each sample only reads its own history. Finish every block before the grid reads neighbors.
        const int block = 64 * 1024;
        if (changes.Length <= block)
            MeasureRange(bgr, 0, changes.Length);
        else
            Parallel.For(0, (changes.Length + block - 1) / block, i =>
                MeasureRange(bgr, i * block, Math.Min((i + 1) * block, changes.Length)));

        initialized = true;
        return changes;
    }

    private void MeasureRange(ReadOnlySpan<byte> bgr, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            int p = i * 3;
            RegionColor current = RegionColor.FromLinear(
                linear[bgr[p + 2]], linear[bgr[p + 1]], linear[bgr[p]]);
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
    }
}
