using System.Diagnostics;
using System.Globalization;
using System.Text;

// The raw diagnostics and filtered views share a capture rectangle, rate and dimensions.
static class LiveCapture
{
    private static string Filter(Size source, Size output, LiveSettings settings, bool showChanges)
    {
        string scale = output == source ? "" : $"scale={output.Width}:{output.Height}:flags=area,";
        // GDI can burst after a stall. Discard grabs less than half a frame apart,
        // then number real samples without synthesizing copies of missed frames.
        string input = $"select='isnan(prev_selected_t)+gte(t-prev_selected_t,0.5/{settings.TargetFps})'," +
            $"settb=1/{settings.TargetFps},setpts=N," + scale;
        if (showChanges)
            return input + "format=bgr24";

        string shader = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Live", "Dampen.glsl"))
            .Replace("BRIGHTNESS_PERCENT", settings.Brightness.ToString(CultureInfo.InvariantCulture))
            .Replace("COLOR_PERCENT", settings.Color.ToString(CultureInfo.InvariantCulture));
        string hex = Convert.ToHexString(Encoding.UTF8.GetBytes(shader));
        int radius = settings.BlendRadius();
        string blend = radius == 0 ? "" : "," + FFmpeg.CenteredBlend(radius);
        // The picture is opaque. Drop the unused alpha channel before buffering and blending.
        return input + $"format=bgra,libplacebo=custom_shader_bin={hex}:dithering=none,format=bgr24" + blend;
    }

    public static async Task ReadAsync(Rectangle source, LiveSettings settings, ChangeMapView? map,
        Func<bool> showMask, Func<byte[], Task> present, CancellationToken stop)
    {
        Size output = settings.ProcessingSize(source.Size);
        string filter = Filter(source.Size, output, settings, map != null);
        AdaptiveDamping? damping = map == null && settings.AdaptiveDamping
            ? new AdaptiveDamping(output, settings) : null;
        CorrectionMaskView? mask = null;
        ProcessStartInfo start = FFmpeg.CreateStartInfo([
            "-f", "gdigrab", "-framerate", settings.TargetFps.ToString(CultureInfo.InvariantCulture),
            "-draw_mouse", "0", "-fpsprobesize", "0", "-probesize", "32",
            "-offset_x", source.X.ToString(), "-offset_y", source.Y.ToString(),
            "-video_size", $"{source.Width}x{source.Height}", "-i", "desktop",
            "-an", "-vf", filter, "-fps_mode", "passthrough", "-pix_fmt", "bgr24",
            "-threads:v", "1", "-f", "rawvideo", "pipe:1"
        ]);
        start.RedirectStandardOutput = true;
        stop.ThrowIfCancellationRequested();
        using Process capture = Process.Start(start)!;
        capture.ErrorDataReceived += (_, line) =>
        {
            if (line.Data != null)
                Console.Error.WriteLine(line.Data);
        };
        capture.BeginErrorReadLine();

        // Killing the writer also unblocks a pending pipe read on Windows.
        using CancellationTokenSource watchdog = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using CancellationTokenRegistration registration = watchdog.Token.Register(() =>
        {
            if (!capture.HasExited)
                capture.Kill();
        });
        try
        {
            byte[] frame = new byte[checked(output.Width * output.Height * 3)];
            // Chroma never exceeds the luma gain, so white sets the ceiling. Allow for rounding.
            byte ceiling = (byte)Math.Min(255, 255 * settings.Brightness / 100 + 4);
            watchdog.CancelAfter(TimeSpan.FromSeconds(10));
            while (!stop.IsCancellationRequested)
            {
                await capture.StandardOutput.BaseStream.ReadExactlyAsync(frame, stop);
                watchdog.CancelAfter(TimeSpan.FromSeconds(3));
                byte[] display = map == null ? frame : map.Render(frame);
                if (display.AsSpan().ContainsAnyExceptInRange((byte)0, ceiling))
                    throw new InvalidDataException("A live frame exceeded the display limit.");
                if (damping != null)
                    display = damping.Apply(display);
                // Keep advancing the real picture even while the mask is visible.
                if (map == null && showMask())
                {
                    mask ??= new CorrectionMaskView(output, settings.Brightness);
                    display = mask.Render(frame, display);
                }
                await present(display); // Wait before reusing either buffer.
            }
        }
        catch (EndOfStreamException) when (!stop.IsCancellationRequested)
        {
            throw new IOException(watchdog.IsCancellationRequested
                ? "Desktop capture timed out."
                : "Desktop capture stopped. Check FFmpeg and GPU support in the console.");
        }
        finally
        {
            if (!capture.HasExited)
                capture.Kill();
            await capture.WaitForExitAsync();
        }
    }
}
