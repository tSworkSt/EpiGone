using System.Diagnostics;

enum RenderMode { Normal, Strict, Baseline }

static class VideoRenderer
{
    private static readonly int[] PreviewSizes = [5, 15, 40];

    // The strongest preset is clarity 0. Anchor black at code 16 and chroma at 128 (limited-range SDR).
    private static string StrictFilter(int clarity)
    {
        int contrast = 22 + 3 * clarity;
        int chroma = 6 + 2 * clarity;
        int radius = FFmpeg.StrictRadius - clarity;

        // Two moving averages give a triangular blend centered on the current time.
        // Clone the end and trim the delay to keep the video aligned with the copied audio.
        return $"lutyuv=y=round(16+{contrast}*(clip(val\\,16\\,235)-16)/100):" +
            $"u=round(128+{chroma}*(val-128)/100):v=round(128+{chroma}*(val-128)/100)," +
            $"settb=1/25,tpad=stop={radius}:stop_mode=clone,setpts=N+STARTPTS," +
            $"{FFmpeg.CenteredBlend(radius)},setpts=PTS-{radius}";
    }

    public static async Task RenderAsync(string inputPath, string outputPath, RenderMode mode,
        double threshold, int maxPulseMs, int clarity, bool testSizes)
    {
        if (!File.Exists(inputPath))
            throw new FileNotFoundException($"Cannot find the video at {inputPath}");

        string output = Path.GetFullPath(outputPath);
        if (!Path.GetExtension(output).Equals(".mkv", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a new .mkv file for the render.");
        string directory = Path.GetDirectoryName(output)!;
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException($"Cannot find the output folder at {directory}");
        if (testSizes)
            output = Path.Combine(directory, Path.GetFileNameWithoutExtension(output) + "-sizes");
        if (File.Exists(output) || Directory.Exists(output))
            throw new IOException($"Refusing to overwrite {output}");

        // Publish the set in a single directory move only after all four files succeed.
        string temporary = Path.Combine(directory, $".epigone-{Guid.NewGuid():N}");
        string full = testSizes ? Path.Combine(temporary, "04-100pct.mkv") : temporary + ".mkv";
        string input = Path.GetFullPath(inputPath);
        DirectoryInfo work = Directory.CreateTempSubdirectory("epigone-");
        Console.WriteLine("FFV1 output can be large. Ctrl+C cancels.");
        using CancellationTokenSource stop = new();
        Console.CancelKeyPress += Cancel;
        try
        {
            if (testSizes)
            {
                Directory.CreateDirectory(temporary);
                Console.WriteLine("Four separate sizes. Even small pictures can flash. Disable player autoplay.");
            }
            string[] video = ["-map", "0:V:0"];
            bool strict = mode == RenderMode.Strict;
            if (mode != RenderMode.Baseline)
            {
                string matrix = await VideoReader.ReadMatrixAsync(input, stop.Token);
                Console.WriteLine("Experimental corrections can leave or introduce visible pulses.");
                Console.WriteLine($"Analyzing brightness and color (rise {threshold}, window {maxPulseMs} ms)...");
                bool hasCorrections = CorrectionPlan.Write(input, work.FullName, threshold, maxPulseMs, stop.Token);
                // Strict also smooths cuts and color changes that never reverse.
                if (hasCorrections || strict)
                    video = MaskArguments(matrix, strict, clarity);
            }

            Console.WriteLine(mode switch
            {
                RenderMode.Baseline => "Rendering an unfiltered baseline...",
                RenderMode.Strict => $"Strict render at clarity {clarity}/5 with 25 fps smoothing...",
                _ => "Rendering full-size frames..."
            });
            ProcessStartInfo start = FFmpeg.CreateStartInfo([
                "-n", "-stats", "-protocol_whitelist", "file,pipe", "-i", input,
                .. video, "-map", "0:a?",
                "-c:v", "ffv1", "-level:v", "3",
                "-fps_mode:v", "passthrough", "-enc_time_base:v", strict ? "filter" : "demux",
                "-c:a", "copy", "-abort_on", "empty_output_stream", full
            ]);
            start.WorkingDirectory = work.FullName;
            await EncodeAsync(start, stop.Token);
            if (testSizes)
            {
                Console.WriteLine("Centering the rendered picture on black at 5%, 15% and 40%...");
                await EncodeAsync(PreviewCommand(full, temporary), stop.Token);
                Directory.Move(temporary, output);
            }
            else
                File.Move(full, output);
            Console.WriteLine($"Render complete. Saved {output}");
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
            if (!testSizes)
                File.Delete(full);
            else if (Directory.Exists(temporary))
            {
                File.Delete(full);
                for (int i = 0; i < PreviewSizes.Length; i++)
                    File.Delete(PreviewPath(temporary, i));
                Directory.Delete(temporary);
            }
            File.Delete(Path.Combine(work.FullName, "mask.raw"));
            File.Delete(Path.Combine(work.FullName, "timing.txt"));
            work.Delete();
        }

        void Cancel(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            stop.Cancel();
        }
    }

    private static string PreviewPath(string folder, int i) =>
        Path.Combine(folder, $"{i + 1:00}-{PreviewSizes[i]}pct.mkv");

    private static ProcessStartInfo PreviewCommand(string full, string folder)
    {
        // Decode the finished result once. Every preview starts from the same corrected pixels.
        List<string> args = ["-n", "-protocol_whitelist", "file,pipe", "-i", full, "-abort_on", "empty_output_stream"];
        for (int i = 0; i < PreviewSizes.Length; i++)
        {
            int percent = PreviewSizes[i];
            // Keep the original canvas and align the inset to the 4:2:0 chroma grid.
            string filter = "split[canvas][picture];[canvas]drawbox=color=black:t=fill[black];" +
                $"[picture]scale=w='max(2,2*round(iw*{percent}/200))':h='max(2,2*round(ih*{percent}/200))':flags=area[small];" +
                "[black][small]overlay=(W-w)/2:(H-h)/2";
            args.AddRange(["-map", "0:V:0", "-map", "0:a?", "-vf", filter,
                "-c:v", "ffv1", "-level:v", "3", "-fps_mode:v", "passthrough", "-enc_time_base:v", "demux",
                "-c:a", "copy", PreviewPath(folder, i)]);
        }
        return FFmpeg.CreateStartInfo([.. args]);
    }

    private static async Task EncodeAsync(ProcessStartInfo start, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        using Process encoder = Process.Start(start)!;
        encoder.ErrorDataReceived += (_, line) =>
        {
            if (line.Data != null)
                Console.Error.WriteLine(line.Data);
        };
        encoder.BeginErrorReadLine();
        try
        {
            await encoder.WaitForExitAsync(stop);
        }
        catch (OperationCanceledException)
        {
            if (!encoder.HasExited)
                encoder.Kill();
            encoder.WaitForExit();
            throw;
        }

        stop.ThrowIfCancellationRequested();
        if (encoder.ExitCode != 0)
            throw new InvalidDataException("FFmpeg could not finish the render.");
    }

    private static string[] MaskArguments(string matrix, bool strict, int clarity)
    {
        // Match the source matrix. Otherwise FFmpeg can color-convert even an all-zero mask.
        string graph =
            "[0:V:0]settb=1/1000,format=yuv420p," +
            (strict ? "fps=25:round=up," : "") + "split[video][ref];" +
            $"[1:v]setparams=range=tv:colorspace={matrix},fsync=file=timing.txt[small];" +
            "[small][ref]scale=rw:rh:flags=bilinear,format=yuv420p[mask];" +
            // x is the video sample, y the mask amount. Move toward black or neutral chroma.
            "[video][mask]lut2=c0=round(x+(16-x)*y/255):" +
            "c1=round(x+(128-x)*y/255):c2=round(x+(128-x)*y/255)" +
            (strict ? "," + StrictFilter(clarity) : "") + "[output]";
        return [
            "-f", "rawvideo", "-video_size", $"{CorrectionPlan.Columns}x{CorrectionPlan.Rows}",
            "-pix_fmt", "yuv444p", "-i", "mask.raw", "-filter_complex", graph, "-map", "[output]"
        ];
    }
}
