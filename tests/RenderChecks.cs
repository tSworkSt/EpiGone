#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ../EpiGone.VideoLab/FFmpeg.cs
using System.Diagnostics;

// Run from the repository root after building VideoLab. No player or downloaded assets needed.
const int width = 96, height = 54, pixels = width * height, frameSize = pixels * 3 / 2;
string app = Path.GetFullPath("EpiGone.VideoLab/bin/Debug/net10.0-windows/EpiGone.VideoLab.dll");
DirectoryInfo folder = Directory.CreateTempSubdirectory("epigone-test-");
string input = Path.Combine(folder.FullName, "source.mkv");
string corrected = Path.Combine(folder.FullName, "corrected.mkv");
string baseline = Path.Combine(folder.FullName, "baseline.mkv");
string reference = Path.Combine(folder.FullName, "reference.mkv");
string strict = Path.Combine(folder.FullName, "strict.mkv");
string clearer = Path.Combine(folder.FullName, "clearer.mkv");
string cut = Path.Combine(folder.FullName, "cut.mkv");
string strictCut = Path.Combine(folder.FullName, "strict-cut.mkv");
string sizes = Path.Combine(folder.FullName, "review-sizes");
try
{
    // A two-frame left-side rise, a chroma reversal, then a lasting step. Skip frame 1 for uneven timing.
    Run(FFmpeg.CreateStartInfo([
        "-f", "lavfi", "-i", $"nullsrc=s={width}x{height}:r=10:d=2",
        "-vf", "geq=lum='if(gte(N,15),160,if(between(N,3,4)*lt(X,W/2),200,90))':" +
            "cb=128:cr='if(eq(N,9),70,175)',select='not(eq(n,1))'",
        "-fps_mode", "passthrough", "-c:v", "ffv1", input
    ]));

    Run(new ProcessStartInfo("dotnet", [app, "--render", input, corrected]));
    Run(new ProcessStartInfo("dotnet", [app, "--render", input, baseline, "--baseline"]));
    byte[] original = Decode(input);
    byte[] result = Decode(corrected);
    Check(original.Length == 19 * frameSize && original.Length == result.Length, "frame count");
    Check(original.SequenceEqual(Decode(baseline)), "unfiltered baseline");

    foreach (int i in new int[] { 2, 3 })
    {
        int left = i * frameSize + 20 * width + 10;
        Check(result[left] < original[left], "bright plateau reduced");
        Check(result[left + 70] == original[left + 70], "distant region unchanged");
    }

    int color = 8 * frameSize + pixels + pixels / 4;
    Check(Math.Abs(result[color] - 128) < Math.Abs(original[color] - 128), "chroma reduced");
    Check(result[8 * frameSize] == original[8 * frameSize], "color-only correction preserves Y plane");
    Check(original.AsSpan(14 * frameSize).SequenceEqual(result.AsSpan(14 * frameSize)), "lasting cut unchanged");

    // Isolated white and red pulses on black, held for 160 ms each.
    Run(FFmpeg.CreateStartInfo([
        "-f", "lavfi", "-i", $"color=black:s={width}x{height}:r=25/4," +
            "drawbox=color=white:t=fill:enable='eq(n,7)',drawbox=color=red:t=fill:enable='eq(n,20)'",
        "-frames:v", "28", "-c:v", "ffv1", reference
    ]));
    Run(new ProcessStartInfo("dotnet", [app, "--render", reference, strict, "--strict"]));
    byte[] dark = Decode(strict);
    Check(dark.Length == 28 * 4 * frameSize, "strict keeps the final 160 ms at 25 fps");
    Check(dark[0] == 16 && dark[^frameSize] == 16, "black stays black away from pulses");
    for (int frame = 0; frame < 112; frame++)
    {
        int start = frame * frameSize;
        Check(!dark.AsSpan(start, pixels).ContainsAnyExceptInRange((byte)16, (byte)18), "white pulse capped");
        Check(!dark.AsSpan(start + pixels, pixels / 2).ContainsAnyExceptInRange((byte)126, (byte)130),
            "red pulse muted");
    }
    Check(dark[28 * frameSize] > 16, "white pulse retains a faint signal");
    Check(dark[80 * frameSize + pixels + pixels / 4] > 128, "red pulse retains a faint tint");
    Check(Math.Abs(dark[80 * frameSize] - dark[76 * frameSize]) <= 1 &&
        Math.Abs(dark[80 * frameSize] - dark[84 * frameSize]) <= 1, "red and neighbors have similar luma");

    // A lasting cut produces no local pulse mask. Strict must still damp it.
    Run(FFmpeg.CreateStartInfo([
        "-f", "lavfi", "-i", $"color=black:s={width}x{height}:r=25/4,drawbox=color=white:t=fill:enable='gte(n,7)'",
        "-frames:v", "15", "-c:v", "ffv1", cut
    ]));
    Run(new ProcessStartInfo("dotnet", [app, "--render", cut, strictCut, "--strict"]));
    Run(new ProcessStartInfo("dotnet", [app, "--render", cut, clearer, "--strict", "--clarity", "1"]));
    byte[] step = Decode(strictCut);
    byte[] lighter = Decode(clearer);
    Check(step.Length == 60 * frameSize && lighter.Length == step.Length, "clarity keeps duration");
    Check(step[28 * frameSize] is > 16 and < 64 && step[^frameSize] == 64, "lasting cut smoothed and capped");
    Check(lighter[^frameSize] == 71, "first manual clarity step");

    // The final frame of the cut is uniform. Check the entire inset and its black surround.
    string review = Path.Combine(folder.FullName, "review.mkv");
    Run(new ProcessStartInfo("dotnet", [app, "--render", cut, review, "--strict", "--test-sizes"]));
    Check(Directory.GetFiles(sizes).Length == 4 && !File.Exists(review), "exactly four files");
    Check(Decode(Path.Combine(sizes, "04-100pct.mkv")).SequenceEqual(step), "full result unchanged");
    CheckInset("01-5pct.mkv", 4, 2);
    CheckInset("02-15pct.mkv", 14, 8);
    CheckInset("03-40pct.mkv", 38, 22);

    void CheckInset(string name, int w, int h)
    {
        byte[] preview = Decode(Path.Combine(sizes, name));
        Check(preview.Length == step.Length, $"{name} frame count");
        int left = (width - w) / 4 * 2;
        int top = (height - h) / 4 * 2;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            bool inside = x >= left && x < left + w && y >= top && y < top + h;
            int luma = preview[preview.Length - frameSize + y * width + x];
            Check(luma == (inside ? 64 : 16), name);
        }
    }

    Console.WriteLine("Render checks passed.");
}
finally
{
    File.Delete(input);
    File.Delete(corrected);
    File.Delete(baseline);
    File.Delete(reference);
    File.Delete(strict);
    File.Delete(clearer);
    File.Delete(cut);
    File.Delete(strictCut);
    if (Directory.Exists(sizes))
    {
        foreach (string file in Directory.GetFiles(sizes))
            File.Delete(file);
        Directory.Delete(sizes);
    }
    folder.Delete();
}

static byte[] Decode(string path) => Run(FFmpeg.CreateStartInfo([
    "-i", path, "-fps_mode", "passthrough", "-pix_fmt", "yuv420p", "-f", "rawvideo", "pipe:1"
]));

static byte[] Run(ProcessStartInfo start)
{
    start.UseShellExecute = false;
    start.RedirectStandardOutput = true;
    start.RedirectStandardError = false;
    using Process process = Process.Start(start)!;
    using MemoryStream data = new();
    process.StandardOutput.BaseStream.CopyTo(data);
    process.WaitForExit();
    Check(process.ExitCode == 0, start.FileName);
    return data.ToArray();
}

static void Check(bool success, string name)
{
    if (!success)
        throw new InvalidOperationException($"Failed check — {name}");
}
