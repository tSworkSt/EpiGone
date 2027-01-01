const string renderUsage = "--render \"clip.mp4\" \"render.mkv\" [--strict [--clarity 0-5] | --threshold 0.10 | --baseline] [--test-sizes]";

if (args is ["--help"])
{
    Console.WriteLine($"""
        EpiGone VideoLab

        dotnet run                      Open the stopped Live mirror (also --live).
        dotnet run -- {renderUsage}

        In Live, Space starts or stops capture and S opens settings.
        T toggles click-through. The lower-left strip shows how to regain control.

        --strict starts at maximum damping (clarity 0).
        --test-sizes writes four files at 5%, 15%, 40% and 100% in render-sizes.
        """);
    return;
}

try
{
    if (args is [] or ["--live"])
    {
        LiveMirror.Run();
        return;
    }

    if (args is not ["--render", ..])
        throw new ArgumentException("Expected --live or --render. Use --help for examples.");

    int sizesIndex = Array.IndexOf(args, "--test-sizes");
    bool testSizes = sizesIndex >= 3;
    if (testSizes)
        args = [.. args[..sizesIndex], .. args[(sizesIndex + 1)..]];

    int clarity = 0;
    (RenderMode mode, double threshold) = args switch
    {
        [_, _, _] => (RenderMode.Normal, 0.10),
        [_, _, _, "--threshold", string value] => (RenderMode.Normal, ParseThreshold(value)),
        [_, _, _, "--strict"] => (RenderMode.Strict, 0.04),
        [_, _, _, "--strict", "--clarity", string level] when int.TryParse(level, out clarity)
            && clarity is >= 0 and <= 5 => (RenderMode.Strict, 0.04),
        [_, _, _, "--baseline"] => (RenderMode.Baseline, 0.0),
        _ => throw new ArgumentException($"Usage is {renderUsage}.")
    };
    await VideoRenderer.RenderAsync(args[1], args[2], mode, threshold, PulseMap.MaxPulseMs, clarity, testSizes);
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
