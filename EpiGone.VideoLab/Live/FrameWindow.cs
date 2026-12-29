using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

// Adaptive blending needs both a smoothed picture and its untouched shader-only center.
// Keep them on this side of the pipe so FFmpeg only sends the newest shaded picture.
sealed class FrameWindow
{
    private const int BlockBytes = 64 * 1024;
    private static readonly ParallelOptions Workers = new()
    {
        MaxDegreeOfParallelism = Math.Min(6, Environment.ProcessorCount)
    };

    private readonly int radius, delay;
    private readonly byte[]?[] shaded, firstPass;
    private readonly ushort[] firstSum, secondSum;
    private readonly byte[] average;
    private long captured;

    public FrameWindow(int frameBytes, int radius, int delay)
    {
        int taps = radius + 1;
        if (radius < 1 || radius > ushort.MaxValue / 255 - 1)
            throw new ArgumentOutOfRangeException(nameof(radius));
        if (delay < radius)
            throw new ArgumentOutOfRangeException(nameof(delay));

        this.radius = radius;
        this.delay = delay;
        shaded = new byte[delay + 1][];
        firstPass = new byte[radius][];
        firstSum = new ushort[frameBytes];
        secondSum = new ushort[frameBytes];

        // Match the byte rounding of each tmix pass, including ties.
        average = new byte[taps * 255 + 1];
        for (int sum = 0; sum < average.Length; sum++)
            average[sum] = (byte)((sum + taps / 2) / taps);
    }

    // Fill each ring slot directly from the pipe. Allocate only as the history fills.
    private byte[] Picture(long index) => shaded[index % shaded.Length] ??= new byte[firstSum.Length];
    public byte[] Input => Picture(captured);

    // Call once per complete input, including during detector warmup. The returned
    // center can be edited in place, but the next pipe read will reuse its slot.
    public byte[]? Advance(byte[] full)
    {
        if (full.Length != firstSum.Length)
            throw new ArgumentException("Expected one complete BGR frame.", nameof(full));

        long centerIndex = captured++ - delay;
        long newest = centerIndex + radius;
        if (newest < 0)
            return null;

        byte[] entering = Picture(newest);
        byte[] center = Picture(Math.Max(0, centerIndex));
        byte[] middle = firstPass[newest % radius] ??= new byte[full.Length];
        byte[] oldestMiddle = newest < radius ? Picture(0) : middle;

        void BlendBlock(int block)
        {
            int begin = block * BlockBytes;
            int end = begin + Math.Min(BlockBytes, full.Length - begin);
            if (newest == 0)
            {
                // Before capture started, both passes repeat the first sample.
                for (int p = begin; p < end; p++)
                    firstSum[p] = secondSum[p] = (ushort)(entering[p] * radius);
            }

            // Each sum carries the last radius samples. Add one, round, then
            // retire the oldest immediately so the caller can overwrite center.
            if (Avx2.IsSupported && radius < 255)
                begin = BlendVectors(entering, center, middle, oldestMiddle, full, begin, end);
            for (int p = begin; p < end; p++)
            {
                int first = firstSum[p] + entering[p];
                byte value = average[first];
                int second = secondSum[p] + value;
                firstSum[p] = (ushort)(first - center[p]);
                secondSum[p] = (ushort)(second - oldestMiddle[p]);
                middle[p] = value;
                full[p] = average[second];
            }
        }

        int blocks = 1 + (full.Length - 1) / BlockBytes;
        if (blocks == 1 || Workers.MaxDegreeOfParallelism == 1)
        {
            for (int block = 0; block < blocks; block++)
                BlendBlock(block);
        }
        else
            Parallel.For(0, blocks, Workers, BlendBlock);

        return centerIndex < 0 ? null : center;
    }

    // Work on 16 channels at a time. Leave incomplete blocks to the scalar loop.
    private int BlendVectors(byte[] entering, byte[] center, byte[] middle, byte[] oldestMiddle,
        byte[] full, int start, int end)
    {
        int taps = radius + 1;
        Vector256<ushort> divisor = Vector256.Create((ushort)taps);
        Vector256<ushort> bias = Vector256.Create((ushort)(taps / 2));
        Vector256<ushort> reciprocal = Vector256.Create((ushort)((65536 + taps - 1) / taps));

        Vector256<ushort> Mean(Vector256<ushort> sum)
        {
            // MultiplyHigh divides the product by 65536. Rounding the reciprocal
            // up gives the exact quotient or one too many. A true comparison
            // produces all one bits, which subtracts one when added.
            Vector256<ushort> rounded = sum + bias;
            Vector256<ushort> quotient = Avx2.MultiplyHigh(rounded, reciprocal);
            return quotient + Vector256.GreaterThan(quotient * divisor, rounded);
        }

        static Vector256<ushort> Expand(byte[] pixels, int p) =>
            Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref pixels[p])).AsUInt16();

        int p = start;
        for (; p <= end - Vector256<ushort>.Count; p += Vector256<ushort>.Count)
        {
            Vector256<ushort> first = Vector256.LoadUnsafe(ref firstSum[p]) + Expand(entering, p);
            Vector256<ushort> value = Mean(first);
            Vector256<ushort> second = Vector256.LoadUnsafe(ref secondSum[p]) + value;
            (first - Expand(center, p)).StoreUnsafe(ref firstSum[p]);
            (second - Expand(oldestMiddle, p)).StoreUnsafe(ref secondSum[p]);
            Vector256.Narrow(value, Vector256<ushort>.Zero).GetLower().StoreUnsafe(ref middle[p]);
            Vector256.Narrow(Mean(second), Vector256<ushort>.Zero).GetLower().StoreUnsafe(ref full[p]);
        }
        return p;
    }
}
