using System.Diagnostics;
using System.Globalization;
using System.Text;

// The raw diagnostics and filtered views share a capture rectangle, rate and dimensions.
static class LiveCapture
{
    internal static string Filter(Size source, Size output, LiveSettings settings, bool rawDiagnostic)
    {
        string scale = output == source ? "" : $"scale={output.Width}:{output.Height}:flags=area,";
        // GDI can burst after a stall. Discard grabs less than half a frame apart,
        // then number real samples without synthesizing copies of missed frames.
        string input = $"select='isnan(prev_selected_t)+gte(t-prev_selected_t,0.5/{settings.TargetFps})'," +
            $"settb=1/{settings.TargetFps},setpts=N," + scale;
        if (rawDiagnostic)
            return input + "format=bgr24";

        using Stream sourceCode = typeof(LiveCapture).Assembly.GetManifestResourceStream("Dampen.glsl")
            ?? File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Live", "Dampen.glsl"));
        using StreamReader reader = new(sourceCode);
        string shader = reader.ReadToEnd()
            .Replace("BRIGHTNESS_PERCENT", settings.Brightness.ToString(CultureInfo.InvariantCulture))
            .Replace("COLOR_PERCENT", settings.Color.ToString(CultureInfo.InvariantCulture));
        string hex = Convert.ToHexString(Encoding.UTF8.GetBytes(shader));
        bool pulses = settings.UsesPulseCorrection();
        if (pulses)
            input += "split[fx][raw];[fx]";

        string picture = input + $"format=bgra,libplacebo=custom_shader_bin={hex}:dithering=none,format=bgr24";
        if (!settings.UsesAdaptiveBlending())
        {
            // A single finished picture is enough here. Leave its history in FFmpeg.
            int radius = settings.SmoothingFrames();
            int delay = settings.PictureDelayFrames();
            if (delay > radius)
                picture += "," + Delay(delay - radius);
            if (radius > 0)
                picture += "," + FFmpeg.CenteredBlend(radius, trimStart: !pulses);
        }

        // Adaptive mode sends the current shaded frame. FrameWindow aligns it with
        // the detector in C#. The detector always receives the newest raw sample.
        return pulses
            ? picture + "[picture];[raw]format=bgr24[sample];[picture][sample]vstack=inputs=2:shortest=1"
            : picture;
    }

    private static string Delay(int frames) => $"tpad=start={frames}:start_mode=clone,setpts=N";

    public static async Task ReadAsync(Rectangle source, LiveSettings settings, Func<byte[], byte[]>? diagnostic,
        Func<LiveView> getView, Func<byte[], Task> present, CancellationToken stop)
    {
        Size output = settings.ProcessingSize(source.Size);
        string filter = Filter(source.Size, output, settings, diagnostic != null);
        AdaptiveBlend? blending = diagnostic == null && settings.UsesAdaptiveBlending()
            ? new AdaptiveBlend(output, settings) : null;
        AdaptiveDamping? damping = diagnostic == null && settings.AdaptiveDamping
            ? new AdaptiveDamping(output, settings) : null;
        PulseCorrection? pulses = diagnostic == null && settings.UsesPulseCorrection()
            ? new PulseCorrection(output, settings) : null;
        CorrectionMaskView? mask = null;
        PulseOverlay? overlay = null;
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
            FrameWindow? window = blending == null ? null
                : new FrameWindow(frame.Length, settings.SmoothingFrames(), settings.PictureDelayFrames());
            byte[] raw = pulses == null ? [] : new byte[frame.Length];
            // Chroma never exceeds the luma gain, so white sets the ceiling. Allow for rounding.
            byte ceiling = (byte)Math.Min(255, 255 * settings.Brightness / 100 + 4);
            watchdog.CancelAfter(TimeSpan.FromSeconds(10));
            while (!stop.IsCancellationRequested)
            {
                byte[] picture = window?.Input ?? frame;
                await capture.StandardOutput.BaseStream.ReadExactlyAsync(picture, stop);
                if (pulses != null)
                    await capture.StandardOutput.BaseStream.ReadExactlyAsync(raw, stop);
                // Receiving a complete packet counts as progress even while lookahead fills.
                watchdog.CancelAfter(TimeSpan.FromSeconds(3));
                // Check every shaded input before it enters the history, even during warmup.
                // Raw diagnostic frames must first be mapped to their dim display palette.
                byte[] display = diagnostic == null ? picture : diagnostic(picture);
                if (display.AsSpan().ContainsAnyExceptInRange((byte)0, ceiling))
                    throw new InvalidDataException("A live frame exceeded the display limit.");

                bool pulseReady = pulses?.Observe(raw) ?? true;
                byte[]? center = window?.Advance(frame);
                if (!pulseReady || (window != null && center == null))
                    continue;
                if (blending != null && center != null)
                    display = blending.Apply(frame, center, pulses);
                if (damping != null)
                    display = damping.Apply(display);
                if (blending != null && center != null)
                    display = blending.ApplyScrollDetail(display, center);
                if (pulses != null)
                    display = pulses.Apply(display);
                // Keep advancing the real picture even while the mask is visible.
                LiveView view = getView();
                if (pulses != null && view is LiveView.Overlay or LiveView.Together)
                {
                    // Observe has finished with the raw buffer. Reuse it only
                    // after copying the entire filtered picture over its contents.
                    overlay ??= new PulseOverlay(output, settings);
                    display = overlay.Render(display, raw, pulses.PulseFrames, view == LiveView.Together);
                }
                else
                    overlay = null; // No old trails when the overlay is reopened.

                if (diagnostic == null && view is LiveView.Mask or LiveView.Contours)
                {
                    mask ??= new CorrectionMaskView(output, settings.Brightness);
                    display = mask.Render(frame, display, view == LiveView.Contours);
                }
                await present(display); // The next read can overwrite the displayed center.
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
