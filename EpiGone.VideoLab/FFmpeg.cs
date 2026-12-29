using System.Diagnostics;

static class FFmpeg
{
    // Two moving averages give the middle frame the highest weight.
    public const int StrictRadius = 12;

    public static string CenteredBlend(int radius, bool trimStart = true)
    {
        if (radius == 0)
            return "";

        string mix = $"tmix=frames={radius + 1},tmix=frames={radius + 1}";
        return trimStart ? $"{mix},trim=start_frame={radius}" : mix;
    }

    public static ProcessStartInfo CreateStartInfo(string[] arguments)
    {
        return new ProcessStartInfo(FindExecutable(),
            ["-nostdin", "-hide_banner", "-loglevel", "error", "-xerror", .. arguments])
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
    }

    internal static string FindExecutable()
    {
        string? configured = Environment.GetEnvironmentVariable("EPIGONE_FFMPEG");
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim().Trim('"');

        // A private override can live outside the checkout, even when running from VS Code.
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string settings = Path.Combine(profile, ".config", "epigone", "ffmpeg.path");
        if (File.Exists(settings))
        {
            string path = File.ReadAllText(settings).Trim().Trim('"');
            if (Path.IsPathFullyQualified(path) && File.Exists(path))
                return path;
        }

        return "ffmpeg.exe";
    }

    public static async Task<string> ReadMatrixAsync(string input, CancellationToken stop)
    {
        string directory = Path.GetDirectoryName(FindExecutable()) ?? "";
        ProcessStartInfo start = new(Path.Combine(directory, "ffprobe.exe"), [
            "-v", "error", "-protocol_whitelist", "file,pipe", "-select_streams", "V:0",
            "-show_entries", "stream=color_space,color_transfer,color_range", "-of", "default=nw=1", input
        ])
        {
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
        };
        using Process probe = Process.Start(start)!;
        try
        {
            string metadata = await probe.StandardOutput.ReadToEndAsync(stop);
            await probe.WaitForExitAsync(stop);
            if (probe.ExitCode != 0)
                throw new InvalidDataException("FFprobe could not inspect the input video.");

            string matrix = "unknown";
            foreach (string line in metadata.Split('\n', StringSplitOptions.TrimEntries))
            {
                if (line is "color_transfer=smpte2084" or "color_transfer=arib-std-b67" or "color_range=pc")
                    throw new InvalidDataException("Correction currently requires limited-range SDR input.");
                if (line.StartsWith("color_space=", StringComparison.Ordinal))
                    matrix = line["color_space=".Length..];
            }
            return matrix;
        }
        finally
        {
            if (!probe.HasExited)
                probe.Kill();
        }
    }
}
