using System.Drawing;

// One low-resolution mask per source frame. Its three planes control Y, Cb and Cr.
static class CorrectionPlan
{
    public const int Columns = 8, Rows = 6;
    private const int Cells = Columns * Rows;
    private const int HoldMs = 160;
    private const int FadeMs = 300;
    private const int TailMs = HoldMs + FadeMs;
    private const double ColorThreshold = 0.06;
    private const double MinColorLight = RegionColor.MinColorLight;

    private sealed class Sample(int timeMs)
    {
        public int TimeMs { get; } = timeMs;
        public RegionColor[] Colors { get; } = new RegionColor[Cells];
        public byte[] Mask { get; } = new byte[3 * Cells];

        public void Reduce(int cell, double dimming, double desaturation)
        {
            // Overlapping pulses share the strongest correction in each channel.
            Mask[cell] = Math.Max(Mask[cell], (byte)Math.Round(255 * dimming));
            Mask[Cells + cell] = Math.Max(Mask[Cells + cell], (byte)Math.Round(255 * desaturation));
        }

        public void FinishMask()
        {
            // Dimming affects all three planes. Desaturation further attenuates only Cb and Cr.
            for (int i = 0; i < Cells; i++)
            {
                double gain = (1 - Mask[i] / 255.0) * (1 - Mask[Cells + i] / 255.0);
                Mask[Cells + i] = Mask[2 * Cells + i] = (byte)Math.Round(255 * (1 - gain));
            }
        }
    }

    public static bool Write(string input, string folder, double threshold, int maxPulseMs, CancellationToken stop)
    {
        using FileStream masks = File.Create(Path.Combine(folder, "mask.raw"));
        using StreamWriter timing = new(Path.Combine(folder, "timing.txt"));
        List<Sample> window = new();
        Sample? previous = null;
        int next = 1, total = 0, changed = 0;

        foreach ((int timeMs, Bitmap image) in VideoReader.Read(input, stop))
        {
            Sample sample = new(timeMs);
            int w = image.Width / Columns, h = image.Height / Rows;
            for (int i = 0; i < Cells; i++)
            {
                Rectangle area = new(i % Columns * w, i / Columns * h, w, h);
                sample.Colors[i] = MeasureRegion(image, area);
            }
            window.Add(sample);

            // Wait for the return and the end of the color fade, using elapsed time even on VFR video.
            while (next < window.Count && timeMs - window[next].TimeMs > maxPulseMs + TailMs)
                EvaluateNext();
        }

        while (next < window.Count)
            EvaluateNext();
        foreach (Sample sample in window)
            Save(sample);

        Console.WriteLine($"Correction masks on {changed} of {total} frames ({Columns} x {Rows} regions).");
        return changed > 0;

        void EvaluateNext()
        {
            stop.ThrowIfCancellationRequested();
            int start = window[next].TimeMs;
            CheckPeak(window, next, threshold, maxPulseMs);
            next++;

            // Future decisions can still reach back by TailMs. Keep one predecessor for comparisons.
            while (next > 1 && window[0].TimeMs < start - TailMs)
            {
                Save(window[0]);
                window.RemoveAt(0);
                next--;
            }
        }

        void Save(Sample sample)
        {
            timing.WriteLine($"{total} {sample.TimeMs} 1/1000");
            // If all cells are unchanged, hold the correction too. A fade must not animate still images.
            if (previous == null || !sample.Colors.AsSpan().SequenceEqual(previous.Colors))
            {
                sample.FinishMask();
                previous = sample;
            }
            masks.Write(previous.Mask);
            if (previous.Mask.Any(value => value != 0))
                changed++;
            total++;
        }
    }

    private static RegionColor MeasureRegion(Bitmap image, Rectangle area)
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

        return RegionColor.FromLinear(r, g, b, area.Width * area.Height);
    }

    private static void CheckPeak(List<Sample> frames, int start, double threshold, int maxPulseMs)
    {
        for (int cell = 0; cell < Cells; cell++)
        {
            RegionColor before = frames[start - 1].Colors[cell];
            RegionColor peak = frames[start].Colors[cell];
            bool bright = peak.Luminance - before.Luminance > threshold;
            double distance = peak.DistanceTo(before);
            bool colorful = before.Luminance >= MinColorLight && peak.Luminance >= MinColorLight
                && distance > ColorThreshold;

            for (int end = start + 1; end < frames.Count && (bright || colorful); end++)
            {
                if (frames[end].TimeMs - frames[start].TimeMs > maxPulseMs)
                    break;

                RegionColor after = frames[end].Colors[cell];
                if (bright && peak.Luminance - after.Luminance > threshold)
                {
                    double target = Math.Max(before.Luminance, after.Luminance) + threshold / 2;
                    for (int i = start; i < end; i++)
                    {
                        double level = frames[i].Colors[cell].Luminance;
                        if (level > target)
                            frames[i].Reduce(cell, 1 - Math.Sqrt(target / level), 0);
                    }
                    bright = false;
                }

                // A large color step counts only when the color returns toward its starting point.
                if (colorful && after.Luminance >= MinColorLight && peak.DistanceTo(after) > ColorThreshold
                    && before.DistanceTo(after) < distance / 2)
                {
                    FadeColor(frames, cell, frames[start].TimeMs, frames[end].TimeMs);
                    colorful = false;
                }
            }
        }
    }

    private static void FadeColor(List<Sample> frames, int cell, int start, int end)
    {
        // Desaturate both sides of the reversal. Fade back to normal outside that interval.
        foreach (Sample frame in frames)
        {
            int outside = Math.Max(start - frame.TimeMs, frame.TimeMs - end);
            double strength = 1 - Math.Clamp((double)(outside - HoldMs) / FadeMs, 0, 1);
            if (strength > 0)
                frame.Reduce(cell, 0, 0.75 * strength);
        }
    }
}
