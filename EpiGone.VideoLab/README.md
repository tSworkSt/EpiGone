# EpiGone VideoLab

VideoLab reads an SDR video and prints large brightness changes by region. It never plays the clip, changes it, or saves decoded frames.

## Run it

Use Windows, the .NET 10 SDK and a recent FFmpeg build with `-stats_mux_pre` support. Put `ffmpeg.exe` on your `PATH` or see the local setup options below. Open this folder in VS Code and press Run for a four-second demo. These commands also work from the VideoLab folder.

| Command | Input |
| --- | --- |
| `dotnet run` | 40 generated frames, delivered through FFmpeg |
| `dotnet run -- "clip.mp4"` | A local file with the default threshold of 0.30 |
| `dotnet run -- "clip.mp4" --threshold 0.15` | Same file with a lower threshold for this run |
| `dotnet run -- --basics` | The original wallpaper and A–E exercises |

## Read the results

The detector compares the same quarter of the picture in adjacent frames. A rise must exceed the threshold to get a row. A pulse also needs a drop greater than the threshold within 350 ms of the rise. The threshold is an absolute difference in relative luminance. Both `0.15` and `0,15` work.

The completion summary reports how many frames were measured, the last frame's start time and the largest rise, even when it fell below the cutoff. Two regions can pulse at the same time. That adds two regional pulses and one distinct start time. A zero count only describes what these particular settings detected.

## Follow one decision

Start with [Program.cs](Program.cs). The queue holds one timestamp and four numbers per frame. [Brightness.cs](Brightness.cs) calculates them with the same `MeanLuminance` you used on the wallpaper. Indices 0 through 3 are top left, top right, bottom left, bottom right.

1. In `FindDrop`, set a breakpoint on `int durationMs = next.TimeMs - current.TimeMs;`. In VS Code, right-click the breakpoint, choose **Edit Breakpoint** and enter the condition `current.TimeMs == 1500`.
2. Run the demo with F5. Watch `current.TimeMs`, `next.TimeMs`, and `region`. Press F10 to step through the loop.
3. At 1500 ms the bottom right region brightens. The frames at 1600 and 1700 ms stay bright. The first large drop arrives at 1800 ms. The elapsed time is 300 ms.

`foreach` lets you inspect the future without removing it. Only `CheckOldest` calls `Dequeue()`. That lets a future frame become the current frame on a later pass.

## Change one rule

`lookaheadMs` controls how far ahead we collect measurements. `maxSpikeMs` controls how long a rise has to reverse. Keep it within the buffered time. `threshold` is the minimum change to exceed in each direction.

Change `maxSpikeMs` from 350 to 150. Predict which rows will still have a drop, then run again. The rise at 500 ms reverses after 100 ms. The rise at 1500 ms takes 300 ms. The rise at 2500 ms stays bright. Restore 350 when done.

## Scope

These are experimental settings for a learning exercise. Counts are per region, so a change across the entire frame can count four times. We resize to 96 × 54 and approximate sRGB luminance. Small patches, gradual changes, dark pulses and color-only changes can escape this rule. The last second uses only the frames that remain. A missing drop means none was observed in the available window. The count cannot establish viewing safety.

## Local FFmpeg setup

[VideoReader.cs](VideoReader.cs) uses FFmpeg's [per-frame timestamps and packet sizes](https://ffmpeg.org/ffmpeg.html#Advanced-options). It checks the following locations in order.

1. The `EPIGONE_FFMPEG` environment variable, if set to an executable path.
2. The optional file `%USERPROFILE%\.config\epigone\ffmpeg.path`, containing the full executable path on one line.
3. `ffmpeg.exe` on the system search path.

The first two options keep machine-specific settings outside the repository. The basics exercise runs without FFmpeg.
