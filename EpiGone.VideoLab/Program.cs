using System.Drawing;

const int lookaheadMs = 1000;
const int maxSpikeMs = PulseMap.MaxPulseMs;
const string renderUsage = "--render \"clip.mp4\" \"render.mkv\" [--strict [--clarity 0-5] | --threshold 0.10 | --baseline] [--test-sizes]";
double threshold = 0.30;

if (args is ["--basics"])
{
    Basics.Run();
    return;
}

if (args is ["--help"])
{
    Console.WriteLine("dotnet run -- [\"clip.mp4\"] [--threshold 0.15]");
    Console.WriteLine($"dotnet run -- {renderUsage}");
    Console.WriteLine("--strict starts at maximum damping (clarity 0). Higher clarity is opt-in.");
    Console.WriteLine("--test-sizes writes four separate files in render-sizes at 5%, 15%, 40% and 100%.");
    Console.WriteLine("dotnet run -- --live   Space starts or stops capture. S opens settings.");
    Console.WriteLine("T toggles click-through on the live picture. Follow the lower-left shortcut to restore control.");
    Console.WriteLine("C toggles the correction mask. B toggles its Bézier outlines. M toggles the change map. Q toggles its grid.");
    Console.WriteLine("P toggles the pulse map. Amber means incomplete lookahead, red a pulse, blue a sustained rise.");
    Console.WriteLine("Omit the path for the demo. Use --basics for the original A-E exercise.");
    return;
}

Queue<Frame> pending = new();
Frame? previous = null;
int frameCount = 0;
int riseCount = 0;
int spikeCount = 0;
int distinctStarts = 0;
int lastSpikeMs = -1;
double largestRise = 0;
int largestRiseMs = 0;
int largestRegion = 0;

try
{
    if (args is ["--live"])
    {
        LiveMirror.Run();
        return;
    }

    if (args is ["--render", ..])
    {
        int sizesIndex = Array.IndexOf(args, "--test-sizes");
        bool testSizes = sizesIndex >= 3;
        if (testSizes)
            args = [.. args[..sizesIndex], .. args[(sizesIndex + 1)..]];

        int clarity = 0;
        (RenderMode mode, double renderThreshold) = args switch
        {
            [_, _, _] => (RenderMode.Normal, 0.10),
            [_, _, _, "--threshold", string value] => (RenderMode.Normal, ParseThreshold(value)),
            [_, _, _, "--strict"] => (RenderMode.Strict, 0.04),
            [_, _, _, "--strict", "--clarity", string level] when int.TryParse(level, out clarity)
                && clarity is >= 0 and <= 5 => (RenderMode.Strict, 0.04),
            [_, _, _, "--baseline"] => (RenderMode.Baseline, 0.0),
            _ => throw new ArgumentException($"Usage is {renderUsage}.")
        };
        await VideoRenderer.RenderAsync(args[1], args[2], mode, renderThreshold, maxSpikeMs, clarity, testSizes);
        return;
    }

    string? path = null;
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--threshold")
        {
            threshold = ParseThreshold(++i < args.Length ? args[i] : "");
        }
        else if (path == null && !args[i].StartsWith("--"))
        {
            path = args[i];
        }
        else
        {
            Console.Error.WriteLine("Expected one quoted video path and an optional --threshold value. See --help.");
            Environment.ExitCode = 1;
            return;
        }
    }

    Console.WriteLine(path == null ? "VideoLab   |   4-second demo" : $"VideoLab   |   {Path.GetFileName(path)}");
    Console.WriteLine($"Lookahead {lookaheadMs} ms   |   Max pulse {maxSpikeMs} ms   |   Threshold {threshold:0.00####}");

    foreach ((int timeMs, Bitmap image) in VideoReader.Read(path))
    {
        Frame frame = Brightness.Measure(timeMs, image);
        pending.Enqueue(frame);
        frameCount++;
        if (frameCount == 1)
            Console.WriteLine("Decoding video. Comparing four regions per frame...");

        while (pending.Count >= 2 && frame.TimeMs - pending.Peek().TimeMs >= lookaheadMs)
            CheckOldest();
    }

    // At the end of the video we only have the remaining frames to look ahead into.
    while (pending.Count > 0)
        CheckOldest();

    Console.WriteLine($"Scan complete. Frames measured = {frameCount}   |   Last timestamp = {previous!.TimeMs} ms");
    Console.WriteLine($"Regional rises = {riseCount}   |   Regional pulses = {spikeCount}   |   Distinct start times = {distinctStarts}");
    if (largestRise > 0)
        Console.WriteLine($"Largest one-frame rise = {largestRise:F4} at {largestRiseMs} ms ({Brightness.Regions[largestRegion]}).");

    if (frameCount == 1)
        Console.WriteLine("Only one frame was available. A comparison needs at least two.");
    else if (largestRise <= threshold)
        Console.WriteLine($"No region rose by more than {threshold:0.00####} between adjacent frames.");
    else if (spikeCount == 0)
        Console.WriteLine($"No matching drop exceeded {threshold:0.00####} within {maxSpikeMs} ms of a rise.");
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Render canceled.");
    Environment.ExitCode = 130;
}
catch (System.ComponentModel.Win32Exception error)
{
    Console.Error.WriteLine($"Check ffmpeg.exe and ffprobe.exe on PATH or beside EPIGONE_FFMPEG. {error.Message}");
    Environment.ExitCode = 1;
}
catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine(error.Message);
    Environment.ExitCode = 1;
}

static double ParseThreshold(string text)
{
    if (!double.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint,
        System.Globalization.CultureInfo.InvariantCulture, out double value) ||
        !double.IsFinite(value) || value < 0 || value > 1)
        throw new ArgumentException("Use --threshold with a number from 0 to 1, for example 0.15.");
    return value;
}

void CheckOldest()
{
    Frame current = pending.Dequeue();

    if (previous != null)
    {
        for (int region = 0; region < Brightness.Regions.Length; region++)
            CheckRegion(previous, current, region);
    }

    previous = current;
}

void CheckRegion(Frame before, Frame current, int region)
{
    double rise = current.Luminance[region] - before.Luminance[region];

    // Measure even the changes we are about to filter out.
    if (rise > largestRise)
    {
        largestRise = rise;
        largestRiseMs = current.TimeMs;
        largestRegion = region;
    }

    if (rise <= threshold)
        return;

    if (riseCount == 0)
        Console.WriteLine("Time       Region          Local rise   Whole rise   First qualifying drop");
    riseCount++;
    double globalRise = current.Luminance.Average() - before.Luminance.Average();
    Console.Write($"{current.TimeMs,5} ms   {Brightness.Regions[region],-13}   {rise,6:F4}       {globalRise,7:F4}    ");

    Frame? drop = FindDrop(current, region);
    if (drop == null)
    {
        Console.WriteLine("No drop observed in window");
        return;
    }

    spikeCount++;
    // Regions in one frame share a timestamp. Count that start time only once.
    if (current.TimeMs != lastSpikeMs)
    {
        distinctStarts++;
        lastSpikeMs = current.TimeMs;
    }

    Console.WriteLine($"{drop.TimeMs} ms (+{drop.TimeMs - current.TimeMs} ms)");
}

// At this point the queue contains only frames that follow the rise.
Frame? FindDrop(Frame current, int region)
{
    foreach (Frame next in pending)
    {
        int durationMs = next.TimeMs - current.TimeMs;
        if (durationMs > maxSpikeMs)
            break;

        double fall = current.Luminance[region] - next.Luminance[region];
        if (fall > threshold)
            return next;
    }

    return null;
}
