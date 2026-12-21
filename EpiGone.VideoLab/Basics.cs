using System.Drawing;
using DemoFrame = (string Name, int TimeMs, double Luminance);

// Run the original wallpaper and A-E exercise with dotnet run -- --basics.
static class Basics
{
    public static void Run()
    {
        using Bitmap image = new Bitmap(@"C:\Windows\Web\Wallpaper\Windows\img0.jpg");

        Color pixel = image.GetPixel(image.Width / 2, image.Height / 2);

        Console.WriteLine($"RGB ({pixel.R}, {pixel.G}, {pixel.B})");

        Console.WriteLine($"Luminance = {Brightness.GetLuminance(pixel):F4}");

        DemoFrame[] frames =
        {
            ("A", 0,    0.10),
            ("B", 33,   0.95),
            ("C", 66,   0.12),
            ("D", 99,   0.11),
            ("E", 1100, 0.13)
        };

        Queue<DemoFrame> pending = new();

        const int lookaheadMs = 1000;
        const double threshold = 0.30;

        // The first frame has no earlier neighbor, so compare it with itself.
        DemoFrame previous = frames[0];

        foreach (DemoFrame frame in frames)
        {
            pending.Enqueue(frame);

            // Keep at least one frame after current so we can inspect its neighbor.
            while (pending.Count >= 2 && frame.TimeMs - pending.Peek().TimeMs >= lookaheadMs)
            {
                DemoFrame current = pending.Dequeue();
                DemoFrame next = pending.Peek();

                double rise = current.Luminance - previous.Luminance;
                double fall = current.Luminance - next.Luminance;
                double output = current.Luminance;

                if (rise > threshold && fall > threshold)
                {
                    output = AverageLuminance(previous, next);
                }

                Console.WriteLine($"{current.Name} | Original: {current.Luminance:F2} | Output: {output:F2}");
                previous = current;
            }
        }

        static double AverageLuminance(DemoFrame left, DemoFrame right) =>
            (left.Luminance + right.Luminance) / 2.0;
    }
}
