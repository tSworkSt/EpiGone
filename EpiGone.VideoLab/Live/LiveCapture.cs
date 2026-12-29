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
        bool adaptive = settings.UsesAdaptiveBlending();
        int radius = settings.SmoothingFrames();
        int delay = settings.PictureDelayFrames();
        // tmix already centers the picture on n - radius. Only queue the difference
        // when the pulse detector needs a longer view into the future.
        string blend = FFmpeg.CenteredBlend(radius, trimStart: false);
        if (delay > radius)
            blend += (radius == 0 ? "" : ",") + Delay(delay - radius);
        // The picture is opaque. Drop the unused alpha channel before buffering and blending.
        string shaderFilter = $"format=bgra,libplacebo=custom_shader_bin={hex}:dithering=none,format=bgr24";
        if (pulses)
            input += "split[fx][raw];[fx]";

        if (adaptive)
        {
            // Both picture branches refer to n - delay. The detector still gets sample n.
            string pair = input + shaderFilter + $",split[long][detail];[long]{blend}[picture];" +
                $"[detail]{Delay(delay)}[center];";
            if (pulses)
                return pair + "[raw]format=bgr24[sample];[picture][center][sample]vstack=inputs=3:shortest=1";
            return pair + $"[picture][center]vstack=inputs=2:shortest=1,trim=start_frame={delay}";
        }

        string picture = input + shaderFilter + (blend.Length == 0 ? "" : "," + blend);
        if (pulses)
            return picture + "[picture];[raw]format=bgr24[sample];[picture][sample]vstack=inputs=2:shortest=1";
        return delay == 0 ? picture : picture + $",trim=start_frame={delay}";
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
            byte[] center = blending == null ? [] : new byte[frame.Length];
            byte[] raw = pulses == null ? [] : new byte[frame.Length];
            // Chroma never exceeds the luma gain, so white sets the ceiling. Allow for rounding.
            byte ceiling = (byte)Math.Min(255, 255 * settings.Brightness / 100 + 4);
            watchdog.CancelAfter(TimeSpan.FromSeconds(10));
            while (!stop.IsCancellationRequested)
            {
                await capture.StandardOutput.BaseStream.ReadExactlyAsync(frame, stop);
                if (blending != null)
                    await capture.StandardOutput.BaseStream.ReadExactlyAsync(center, stop);
                if (pulses != null)
                    await capture.StandardOutput.BaseStream.ReadExactlyAsync(raw, stop);
                // Receiving a complete packet counts as progress even while lookahead fills.
                watchdog.CancelAfter(TimeSpan.FromSeconds(3));
                if (pulses != null && !pulses.Observe(raw))
                    continue;
                byte[] display = diagnostic == null ? frame : diagnostic(frame);
                if (display.AsSpan().ContainsAnyExceptInRange((byte)0, ceiling) ||
                    center.AsSpan().ContainsAnyExceptInRange((byte)0, ceiling))
                    throw new InvalidDataException("A live frame exceeded the display limit.");
                if (blending != null)
                    display = blending.Apply(frame, center, pulses);
                if (damping != null)
                    display = damping.Apply(display);
                if (blending != null)
                    display = blending.ApplyScrollDetail(display, center);
                if (pulses != null)
                    display = pulses.Apply(display);
                // Keep advancing the real picture even while the mask is visible.
                LiveView view = getView();
                if (diagnostic == null && view is LiveView.Mask or LiveView.Contours)
                {
                    mask ??= new CorrectionMaskView(output, settings.Brightness);
                    display = mask.Render(frame, display, view == LiveView.Contours);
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
