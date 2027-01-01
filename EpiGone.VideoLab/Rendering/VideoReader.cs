using System.Diagnostics;
using System.Drawing;

// The renderer aligns each mask with the original presentation timestamp.
static class VideoReader
{
    public static async Task<string> ReadMatrixAsync(string input, CancellationToken stop)
    {
        string directory = Path.GetDirectoryName(FFmpeg.FindExecutable()) ?? "";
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

    public static IEnumerable<(int TimeMs, Bitmap Image)> Read(string input, CancellationToken cancellation)
    {
        // Each bitmap goes to stdout. Its presentation time in ms and byte count go to stderr.
        ProcessStartInfo start = FFmpeg.CreateStartInfo([
            "-protocol_whitelist", "file,pipe", "-i", input,
            "-map", "0:V:0", "-vf", "scale=96:54:flags=area",
            "-fps_mode", "passthrough", "-enc_time_base", "1:1000",
            "-c:v", "bmp", "-pix_fmt", "bgr24",
            "-stats_mux_pre", "pipe:2", "-stats_mux_pre_fmt", "{pts} {size}",
            "-f", "image2pipe", "pipe:1"
        ]);
        start.RedirectStandardOutput = true;

        using Process decoder = Process.Start(start)!;
        try
        {
            int? lastTimeMs = null;
            while (decoder.StandardError.ReadLine() is string line)
            {
                cancellation.ThrowIfCancellationRequested();
                string[] fields = line.Split(' ');
                if (fields.Length != 2 || !int.TryParse(fields[0], out int timeMs) ||
                    !int.TryParse(fields[1], out int size) || size is < 54 or > 20000)
                    throw new InvalidDataException($"FFmpeg reported {line}");
                if (timeMs < 0 || timeMs < lastTimeMs)
                    throw new InvalidDataException("Video timestamps went backwards.");

                byte[] bytes = new byte[size];
                decoder.StandardOutput.BaseStream.ReadExactly(bytes);
                using MemoryStream data = new(bytes);
                using Bitmap image = new(data);
                lastTimeMs = timeMs;

                // The caller must finish measuring before advancing to the next bitmap.
                yield return (timeMs, image);
            }

            decoder.WaitForExit();
            cancellation.ThrowIfCancellationRequested();
            if (decoder.ExitCode != 0 || lastTimeMs == null)
                throw new InvalidDataException("FFmpeg could not decode the video.");
        }
        finally
        {
            if (!decoder.HasExited)
            {
                decoder.Kill();
                decoder.WaitForExit();
            }
        }
    }
}
