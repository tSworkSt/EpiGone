# EpiGone VideoLab

VideoLab can scan an SDR video, render a corrected copy or apply a live shader to the desktop region behind its window. The file commands leave the input untouched.

## Run it

Use Windows, the .NET 10 SDK and a recent FFmpeg build with `ffprobe.exe`, `-stats_mux_pre`, `fsync`, `scale` with reference dimensions, `lut2` and FFV1 support. Put `ffmpeg.exe` on your `PATH` or see the local setup options below. Open this folder in VS Code and press Run for a four-second demo. These commands also work from the VideoLab folder.

| Command | Input |
| --- | --- |
| `dotnet run` | 40 generated frames, delivered through FFmpeg |
| `dotnet run -- "clip.mp4"` | A local file with the default threshold of 0.30 |
| `dotnet run -- "clip.mp4" --threshold 0.15` | Same file with a lower threshold for this run |
| `dotnet run -- --render "clip.mp4" "render.mkv"` | Correct brightness and color at the original frame size |
| `dotnet run -- --render "clip.mp4" "second.mkv" --threshold 0.15` | Raise the brightness threshold from the render default of 0.10 |
| `dotnet run -- --render "clip.mp4" "strict.mkv" --strict` | Maximum damping, fixed at clarity 0 |
| `dotnet run -- --render "clip.mp4" "review.mkv" --strict --test-sizes` | Four separate strict renders in the new `review-sizes` folder |
| `dotnet run -- --render "clip.mp4" "baseline.mkv" --baseline` | Re-encode without any corrections |
| `dotnet run -- --live` | Open the stopped desktop mirror |
| `dotnet run -- --basics` | The original wallpaper and A–E exercises |

## Live desktop mirror

Run `dotnet run --project EpiGone.VideoLab -- --live` from the repository root. This experiment targets one SDR monitor on Windows 10 version 2004 or newer. It requires FFmpeg with [gdigrab](https://ffmpeg.org/ffmpeg-devices.html#gdigrab), [libplacebo](https://ffmpeg.org/ffmpeg-filters.html#libplacebo), a compatible Vulkan driver and `tmix`. Start with a static desktop. VideoLab opens an opaque topmost window with capture stopped.

| Key with the mirror focused | Action |
| --- | --- |
| Space | Start filtering the region behind the window, or stop and clear the preview |
| M | Toggle between the filtered picture and the [change map](#change-map) |
| Q | Open the [adaptive grid](#adaptive-grid) or toggle its lines on the change map |
| S or right-click | Open the [live settings](#live-settings) and see the frame rate |
| F11 | Expand to fullscreen or return to the selected window bounds |
| Esc | Stop capture and close the mirror |

Drag the title bar to select the area and resize the edges to change how much is visible. The filtered picture fills the same desktop rectangle at every processing resolution. Moving or resizing clears the old frames and refills the buffer when the window settles. Minimizing suspends capture.

The window takes mouse input. Moving, minimizing or closing can reveal the unfiltered desktop. Protected surfaces can appear black. Screenshots and recordings may show the underlying desktop instead of the mirror. No video is saved, and audio is untouched, so it leads the delayed picture.

1. [LiveMirror.cs](Live/LiveMirror.cs) asks [Windows to exclude its own window from capture](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity). It refuses to start if Windows rejects the request.
2. [LiveCapture.cs](Live/LiveCapture.cs) samples only the visible client rectangle at the chosen target FPS, excluding the borders and title bar. It scales large regions before the [GPU shader](Live/Dampen.glsl) and frame buffer. The shader applies the same rule everywhere. The offline 8 × 6 correction masks are absent.
3. By default, two moving averages blend 25 frames around a center 12 frames behind capture. At 25 fps the nominal delay is 480 ms plus capture, processing and display time. Slower capture increases the delay. Space stops FFmpeg and discards the buffer. **Flashes can remain. This is a development preview and cannot establish viewing safety.**

### Change map

Press **M** with the mirror focused. You can choose the view before starting capture with Space or switch while it runs. The map uses the same desktop region, processing resolution and target FPS. It compares successive samples after any resizing and before the shader and frame blend. Switching between the filtered picture and the map, moving or resizing the window, and restarting capture all discard the previous sample history. The first sample has no change marks.

| Mark | Meaning |
| --- | --- |
| Amber | Relative luminance rose at this position |
| Cyan | Relative luminance fell at this position |
| Violet | A color change dominates the display at this position |
| Black | No visible change remains at this position |

[ChangeMap.cs](ChangeMap.cs) keeps a signed linear-light luminance difference and a separate chromaticity distance for each sample. It skips color comparisons near black using the offline detector's light floor. [ChangeMapView.cs](Live/ChangeMapView.cs) uses the stronger of the two scaled signals to choose a hue. A faint trace fades over roughly 300 ms. The fade affects only the display. Marker channels are capped at 56 out of 255 or the selected brightness limit, whichever is lower. The map uses its own palette and bypasses the normal color and smoothing sliders.

Motion, cuts and pulses can all leave marks. A moving object can brighten one edge while darkening the opposite edge. The map does not classify flashes or apply local corrections. It can miss detail smaller than a sample and does not establish viewing safety. Press **M** again to return to the filtered picture.

### Adaptive grid

Press **Q** to open the map with grid lines. Press **Q** again to hide or show the lines without clearing the map history. **M** returns to the filtered picture. Try scrolling a few lines of text behind the stationary mirror. The grid should get finer near moving letters while quiet areas stay coarse.

[AdaptiveGrid.cs](AdaptiveGrid.cs) starts with 64 × 64 squares at the processing resolution. Each square can split into four children, down to 8 × 8. The grid looks at how much signed brightness changes and color distances vary within a square. A single sample far from the local average can also trigger a split. Even a strong uniform change can leave a large square intact.

Each measurement includes two extra samples on every side where available. This lets neighboring squares pick up a detail crossing their boundary. The drawn tiles still partition the image without overlap. Splits linger for 300 ms after the last trigger. The grid adds analysis work only while visible and has no effect on the filter.

### Live settings

Press **S** or right-click the mirror. Adjust the sliders, then choose **Apply and save**. The app saves the values in `%USERPROFILE%\.config\epigone\live.json` and restarts the live buffer once if the values changed. Closing the settings window discards unapplied changes. To restore the original damping, click **Defaults** and then **Apply and save**. These settings affect only live mode.

| Slider | Default | Effect |
| --- | --- | --- |
| Brightness | 22% | Amount of encoded luma retained |
| Color | 6% | Amount of color difference retained, capped at the brightness setting |
| Smoothing | 480 ms | Requested delay of the frame blend. Off removes the blend. |
| Processing resolution | 960 px max | Limits the longer side before filtering. Native processes every captured pixel. |
| Target FPS | 25 fps | Requests 10–60 desktop captures per second. Higher values increase work and buffer memory. |

The settings window shows the proposed processing dimensions and the actual rate of filtered frames reaching the window. If that rate stays below your target, try 640 px. The image may look softer. The selected desktop area stays the same.

The blend uses the nearest whole number of frames on each side, with a minimum of one when smoothing is on. The panel shows the resulting nominal delay. For example, 480 ms uses 12 frames on either side at 25 fps and 24 at 50 fps. If the measured rate drops, the same number of frames spans more time. Older settings retain their smoothing value and start at 25 fps.

To check the live path on an interactive Windows desktop, run `dotnet run --file tests/LiveChecks.cs` from the repository root. It uses controlled windows and a temporary settings file to check capture exclusion, damping, native and scaled alignment, map and grid toggles, sliders, frame reporting, persistence, reset and shutdown.

## Render a new file

Choose a new `.mkv` path in an existing folder. Use a limited-range SDR source. The corrected path targets 8-bit YUV 4:2:0 and rejects tagged HDR (PQ or HLG) and full-range video. Unknown color tags can affect accuracy. **Flashes can remain, and the filter can introduce new brightness or color changes.**

1. [VideoReader.cs](VideoReader.cs) decodes a 96 × 54 copy of each frame. [RegionColor.cs](RegionColor.cs) measures the average linear light and [CIE 1976 chromaticity](https://www.w3.org/WAI/WCAG22/Understanding/three-flashes-or-below-threshold.html) in an 8 × 6 grid.
2. [CorrectionPlan.cs](CorrectionPlan.cs) checks each region for a reversal within 350 ms. For a rise and fall above the brightness threshold, it estimates how much to dim the intervening frames. The target is the brighter of the two surrounding levels plus half the threshold. A lasting cut alone produces no local mask.
3. For color, both steps must exceed 0.06 in u′v′ space and the final color must return to within half the original jump of the starting color. Near-black regions are excluded. Saturation is reduced by up to 75% through the reversal, held for 160 ms on either side, then tapered over 300 ms. Repeated measurements keep the previous mask. These values are experimental and independent of `--threshold`.
4. The first pass stores a small rolling window of measurements in memory and writes 144 bytes of mask data plus a timestamp per frame to temporary files. [VideoRenderer.cs](VideoRenderer.cs) uses FFmpeg's [fsync filter](https://ffmpeg.org/ffmpeg-filters.html#fsync) to align each mask with its original frame and interpolates its values across the full image. FFV1 encodes the resulting frames losslessly. Interpolation and the approximate conversion from linear luminance to luma can leave local peaks.

The renderer copies audio tracks. Normal and baseline renders keep variable frame timing, with millisecond rounding in MKV. Incompatible audio can make the render fail. Subtitles, cover art and other video tracks are omitted. Allow extra disk space for lossless video.

A successful render moves the temporary video into place without overwriting an existing file. Ctrl+C cancels the operation. For a comparison, render a second file with `--baseline`, then scan both at the same threshold. Scans only measure brightness in four quadrants, so a zero count can hide local pulses and color reversals.

### Maximum damping

Use `--strict` for the strongest preset. It lowers the regional brightness threshold to 0.04 and applies an additional filter to every frame, including lasting cuts. It assumes limited-range SDR. The result is deliberately very dark, almost monochrome, and can show long motion trails.

1. FFmpeg's `fps` filter puts the video on a 25 fps clock before applying the masks. This gives the blend intermediate steps on low-frame-rate material. It can drop frames from faster inputs.
2. After the local corrections, `lutyuv` retains 22% of the luma signal above black and 6% of each chroma channel's distance from neutral. These percentages refer to encoded samples, not perceived brightness.
3. Two moving averages with `tmix` give the center frame the most weight and blend frames up to 480 ms before and after it. Padding with `tpad` and trimming the delay keep the blend centered. A brief pulse can leave a faint trace in neighboring frames.

Clarity stays at 0 for the entire render. For a separate, less damped export, use `--strict --clarity 1` with a new filename. Each integer step up to 5 adds 3 percentage points of luma, 2 of chroma and shortens each side of the blend by 40 ms. These are experimental settings. They do not measure viewing safety.

### Compare picture sizes

Append `--test-sizes` to a render command. For an output name of `review.mkv`, VideoLab creates a new `review-sizes` folder with exactly four files. The first three show the finished render centered on black at approximately 5%, 15% and 40% of its width and height, rounded to even pixels. The fourth keeps the full rendered picture. All four keep the canvas size and copy the audio. The flag leaves the selected correction mode unchanged, including the uncorrected `--baseline` mode.

The renderer refuses to replace an existing set. It never starts playback. Disable autoplay in your player to avoid advancing to a larger picture. Smaller versions can still flash. For numerical comparisons, measure the full render because the black border lowers whole-frame averages.

### Check the renderer

From the repository root, run `dotnet build EpiGone.slnx -m:1` followed by `dotnet run --file tests/RenderChecks.cs`. The checks generate a small temporary video with uneven frame times. They compare decoded samples for a local bright pulse, a distant unchanged region, a color reversal, a lasting scene change and a baseline render. Strict checks cover white and red pulses on black at 6.25 fps, a lasting cut, output frame count and the first manual clarity step. The size checks verify each inset, the black borders and the unchanged full render. No player opens.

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

[VideoReader.cs](VideoReader.cs) uses FFmpeg's [per-frame timestamps and packet sizes](https://ffmpeg.org/ffmpeg.html#Advanced-options). Both commands use [FFmpeg.cs](FFmpeg.cs) to check the following locations in order. Keep `ffprobe.exe` beside `ffmpeg.exe` when using a custom path.

1. The `EPIGONE_FFMPEG` environment variable, if set to an executable path.
2. The optional file `%USERPROFILE%\.config\epigone\ffmpeg.path`, containing the full executable path on one line.
3. `ffmpeg.exe` on the system search path.

The first two options keep machine-specific settings outside the repository. The basics exercise runs without FFmpeg.
