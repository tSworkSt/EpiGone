using System.Diagnostics;
using System.Drawing;

// FFmpeg handles decoding. The caller only sees a timestamp and a small bitmap.
static class VideoReader
{
    // At 10 frames/sec these are a 100 ms pulse, a 300 ms pulse and a lasting change.
    private const string Demo =
        "color=0x303030:s=320x180:r=10:d=4," +
        "drawbox=0:0:160:90:0xC0C0C0:fill:enable='eq(n,5)'," +
        "drawbox=160:90:160:90:0xC0C0C0:fill:enable='between(n,15,17)'," +
        "drawbox=160:0:160:90:0xC0C0C0:fill:enable='gte(n,25)'";

    public static IEnumerable<(int TimeMs, Bitmap Image)> Read(string? path,
        bool preserveStart = false, CancellationToken cancellation = default)
    {
        if (path != null && !File.Exists(path))
            throw new FileNotFoundException($"Cannot find the video at {path}");

        string[] input = path == null
            ? ["-f", "lavfi", "-i", Demo]
            : ["-protocol_whitelist", "file,pipe", "-i", Path.GetFullPath(path)];

        // Each bitmap goes to stdout. Its presentation time in ms and byte count go to stderr.
        ProcessStartInfo start = FFmpeg.CreateStartInfo([
            .. input,
            "-map", "0:V:0", "-vf", (preserveStart ? "" : "setpts=PTS-STARTPTS,") + "scale=96:54:flags=area",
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

                // Only valid for this iteration. The queue keeps measurements, never this bitmap.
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
