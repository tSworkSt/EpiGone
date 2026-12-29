// Measurements stay independent of the diagnostic palette and any later correction rules.
readonly record struct SampleChange(double LuminanceDelta, double ColorDistance);

sealed class ChangeMap
{
    // One conversion per possible input value instead of three powers per pixel per frame.
    private readonly double[] linear = new double[256];
    private readonly byte[] previous;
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
        previous = new byte[checked(count * 3)];
        changes = new SampleChange[count];
    }

    // One map per capture session. The result is reused on the next call.
    public ReadOnlyMemory<SampleChange> Measure(byte[] bgr)
    {
        if (bgr.Length != previous.Length)
            throw new ArgumentException("Expected one complete BGR frame.", nameof(bgr));

        if (!initialized)
        {
            bgr.CopyTo(previous, 0);
            initialized = true;
            return changes;
        }

        // Each sample only reads its own history. Finish every block before the grid reads neighbors.
        const int block = 64 * 1024;
        if (changes.Length <= block)
            MeasureRange(bgr, 0, changes.Length);
        else
            Parallel.For(0, (changes.Length + block - 1) / block, i =>
                MeasureRange(bgr, i * block, Math.Min((i + 1) * block, changes.Length)));

        return changes;
    }

    private void MeasureRange(ReadOnlySpan<byte> bgr, int start, int end)
    {
        ReadOnlySpan<byte> incoming = bgr.Slice(start * 3, (end - start) * 3);
        Span<byte> history = previous.AsSpan(start * 3, incoming.Length);
        if (incoming.SequenceEqual(history))
        {
            changes.AsSpan(start, end - start).Clear();
            return;
        }

        for (int i = start; i < end; i++)
        {
            int p = i * 3;
            byte b = bgr[p], g = bgr[p + 1], r = bgr[p + 2];
            byte oldB = previous[p], oldG = previous[p + 1], oldR = previous[p + 2];
            if (b == oldB && g == oldG && r == oldR)
            {
                changes[i] = default;
                continue;
            }

            // Store 3 bytes per pixel instead of 3 doubles. Convert only changed pairs.
            RegionColor current = RegionColor.FromLinear(linear[r], linear[g], linear[b]);
            RegionColor before = RegionColor.FromLinear(linear[oldR], linear[oldG], linear[oldB]);
            double delta = current.Luminance - before.Luminance;
            // Chromaticity ratios are unstable near black. Keep measuring brightness there.
            double distance = current.Luminance >= RegionColor.MinColorLight &&
                before.Luminance >= RegionColor.MinColorLight ? current.DistanceTo(before) : 0;
            changes[i] = new SampleChange(delta, distance);
        }
        incoming.CopyTo(history);
    }

}
