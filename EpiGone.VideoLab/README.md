# EpiGone VideoLab

[Live desktop mirror](#live-desktop-mirror) · [Settings](#live-settings) · [Troubleshooting](#troubleshooting) · [Diagnostics](#optional-diagnostics) · [MKV rendering](#render-a-new-file) · [Build and test](#build-and-test)

## Live desktop mirror

Live shows a filtered, delayed copy of the desktop directly behind its window. It targets one SDR display on Windows 10 version 2004 or newer with a Vulkan-capable graphics driver.

**The filter can miss flashes or introduce new brightness and color changes.** Only the area under the window is covered. Start with a still desktop. Live saves no video and leaves audio unchanged, so sound can lead the picture.

If you have the Windows preview, extract the ZIP and open `EpiGone.Live.exe`. See [START-HERE](../packaging/START-HERE.txt) for setup. To run from source, install the .NET 10 SDK and [configure FFmpeg](#local-ffmpeg-setup). All commands in this guide run from the repository root.

```powershell
dotnet run -c Release --project EpiGone.VideoLab
```

The mirror starts stopped. Drag the title bar and resize the edges to cover the region you want. The existing `--live` flag still works.

| Key with the mirror focused | Action |
| --- | --- |
| Space | Start or stop capture and clear the previous frame history |
| S or right-click | Open settings and check the received frame rate |
| T | Toggle click-through after the picture appears |
| F11 | Switch between the selected region and fullscreen |
| Esc | Close the mirror |

**Click-through** sends clicks to the app behind the mirror. They take effect immediately, even when the picture lags. The lower-left strip shows the current state and shortcut. Use **Ctrl+Shift+F8** to regain control. If the strip shows **Alt+Tab → T**, switch back to EpiGone and press **T**. Confirm that the strip says **OFF**.

Pause playback before moving, minimizing or closing the window, switching apps or taking a screenshot. Fullscreen Alt+Tab can briefly expose the original desktop. Win+Shift+S has been reported to close the mirror. Screenshots and recordings may capture the unfiltered desktop.

## Live settings

Press **S**, adjust the controls and choose **Apply and save**. Changed settings restart capture. **Defaults** loads the preset below. Close the settings window to discard unapplied changes. The preview and source builds share `%USERPROFILE%\.config\epigone\live.json`.

| Control | Default | Effect |
| --- | --- | --- |
| Brightness | 50% | Amount of encoded luma retained |
| Color | 40% | Caps color at the brightness setting. The gray part of the track shows the unavailable range. |
| Smoothing radius | 40 ms per side | Blends equal amounts of past and future around the center |
| Pulse lookahead | 280 ms | Buffers future samples for pulse correction and the pulse map |
| Adaptive blending | On | Restores some detail during sustained small changes while retaining the original lookahead |
| Follow scrolling | On | Restores more contrast on matching strokes during horizontal or vertical scrolling. Requires adaptive blending. |
| Pulse correction | On | Slows selected pixels within cells where a rise and drop are confirmed |
| Processing resolution | 1920 px max | Limits the longer side before filtering. Native processes every captured pixel. |
| Target FPS | 24 fps | Requests 10–60 desktop captures per second. Higher values increase work and buffer memory. |
| Adaptive grid damping | On | Limits changes separately in each tile of the filtered picture |
| Grid transition | 150 ms | Time for the grid to cross the full channel range, adjustable from 100 to 1,000 ms in 50 ms steps |
| Feather width | 2 px | Tapers stronger damping into adjacent tiles over 1–4 processing pixels |
| Bézier feathering | On | Extends damping along curved boundaries using the selected feather width |

### Timing the picture

- **Smoothing radius** controls how many positions of a moving object blend together. Lowering it can reduce trails.
- **Pulse lookahead** controls how far ahead the detector can check for a drop. Increasing it can add delay without widening the blend. The detector stops looking for a return after 350 ms. The red range below 280 ms marks a tuning recommendation. Even the preset can miss later returns.
- **Grid transition** controls how quickly individual areas catch up. Shorter transitions also let missed flashes change the picture faster.

[LiveSettings.cs](Live/LiveSettings.cs) rounds durations to whole frames at the target FPS. The longer of the two buffers sets the picture delay. At the defaults, the blend uses three frames and the detector looks seven frames ahead. The picture trails capture by about 292 ms plus processing and display time. If the received FPS falls, the delay grows.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| Slow updates or high memory use | Lower **Processing resolution** first. The same area stays covered. Long histories and high target rates require more memory. |
| Black or old picture | Moving or resizing refills the buffer. Minimizing suspends capture. Protected content can appear black, and some apps pause drawing when covered. |
| Capture stops after a window change | Pause playback. If Live reports an error, press **Space** to retry or **S** to lower the processing resolution. |
| Unexpected squares or trails | Compare the **C** mask with normal motion. The grid and pulse filter can keep parts of an earlier image visible after an object moves. |

The most recent failure report is in `%USERPROFILE%\.config\epigone\live.failure.log`. It can include local paths, settings and a stack trace. Review it before sharing.

### Local FFmpeg setup

Live requires [gdigrab](https://ffmpeg.org/ffmpeg-devices.html#gdigrab), [libplacebo](https://ffmpeg.org/ffmpeg-filters.html#libplacebo) and `tmix`. The [source build](FFmpeg.cs) checks these locations in order.

1. The full path to `ffmpeg.exe` in the `EPIGONE_FFMPEG` environment variable.
2. The full executable path on one line in `%USERPROFILE%\.config\epigone\ffmpeg.path`.
3. `ffmpeg.exe` on your system `PATH`.

The packaged preview uses either configured absolute path first. Otherwise it checks its own copy in `%LOCALAPPDATA%\EpiGone\Tools` and offers a [specific FFmpeg build](https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/tag/autobuild-2026-11-30-12-45) if needed. [PreviewTools.cs](Preview/PreviewTools.cs) checks the download before extraction and leaves the system `PATH` alone.

## Optional diagnostics

These views help explain what the filter is doing. The markers can introduce visible changes. Their colors describe measurements and cannot establish viewing safety.

| Key | What the view shows |
| --- | --- |
| **C** | [Correction mask](CorrectionMask.cs). Brighter gray means a larger difference from the full frame blend. Press **C** again for the picture. |
| **B** | [Bézier outlines](Live/MaskContours.cs) on the mask. This switch only changes the drawing. |
| **O** | [Spatial markers](Live/PulseOverlay.cs) over the filtered picture. Requires pulse correction and nonzero lookahead. |
| **A** | Limit the overlay to simultaneous changes, or restore all markers. |
| **P** | [Pulse map](PulseMap.cs). Red means a rise and return, blue a sustained rise and amber an incomplete observation window. |
| **V** | [Spatial timing](Live/PulseTiming.cs) of confirmed pulses. Requires nonzero lookahead. |
| **M** | [Input changes](ChangeMap.cs). Amber marks brighter areas, cyan darker ones and violet a dominant color change. |
| **Q** | Show or hide the [adaptive grid](AdaptiveGrid.cs) on the change map. **M** returns to the picture. |

On **V** and **O**, cyan marks a pulse traveling across neighboring cells, amber marks cells changing together, violet means both and gray means uncertain timing. Fast motion can also appear amber. Switching into a standalone map restarts capture. The overlay and mask use the existing filtered session.

## How Live processes a frame

1. [LiveMirror](Live/LiveMirror.cs) asks Windows to exclude the mirror from capture. [LiveCapture](Live/LiveCapture.cs) samples its client area, scales it to the processing resolution and applies the [shader](Live/Dampen.glsl). With pulse correction on, it also sends the raw sample to the detector.
2. [FrameWindow](Live/FrameWindow.cs) aligns the center frame with the lookahead and blends neighboring frames. [AdaptiveBlend](Live/AdaptiveBlend.cs) restores some detail during consistent, small movements. With adaptive blending off, FFmpeg performs the fixed blend.
3. [AdaptiveDamping](Live/AdaptiveDamping.cs) limits changes across tiles from 64 × 64 down to 8 × 8 processing pixels. [Smoothstep](Live/DampingFeather.cs) and [Bézier feathering](Live/ContourFeather.cs) soften boundaries. The grid measures the filtered picture, so its tiles can differ from the raw **Q** map.
4. [ScrollTracker](Live/ScrollTracker.cs) can restore detail on matching horizontal or vertical strokes. Pixels held for pulse correction keep their smoothing.
5. [PulseCorrection](Live/PulseCorrection.cs) applies the brightness limits calculated from the raw samples. A pixel remains held through the pulse, the end of the blend and its recovery.

### Pulse correction

[PulseMap](PulseMap.cs) measures average linear luminance in 16 × 16 cells before filtering. A rise above 0.15 on a 0–1 scale needs a drop greater than 0.15 in the same cell within both the lookahead and the 350 ms window. Small changes can disappear in a cell average. A fast cut or movement through a cell can also look like a pulse.

Within each confirmed cell, the filter checks individual pixels before, during and after the rise. It includes moving highlights and handles nested pulses separately. The usual rule passes half of a positive channel step. With grid damping on, the filter first caps that step at the one-second rate. Overlapping holds keep the stricter limit.

### Motion during a pulse

Live checks for steady movement when pulse correction is active and the adaptive grid allows a faster transition than the one-second pulse limit. [PulseMotion.cs](Live/PulseMotion.cs) uses the buffered luminance samples. No additional capture or lookahead is needed.

For a confirmed pulse lasting at least three samples, the filter compares 36 positions around the cell. It tries several directions and refines the closest estimate. On the preceding and following pictures, the average error must stay within eight linear brightness levels and fall by at least 75% compared with a stationary patch.

**Fast movement** from 8 to 12 processing pixels per sample needs a consistent path across five pictures, two on either side of the rise. Each comparison needs at least 24 of the 36 positions in view, and every visible sample must match within eight levels. This check costs extra CPU time and needs the rise to be visible ahead of the displayed frame. With smoothing off, or too little history, fast shifts keep the stricter rate.

A fast object can fill one cell in two consecutive rises. If the second rise lasts only two samples, it must continue the first rise’s verified path to qualify. A brief rise alone keeps the stricter rate.

Each selected pixel must also stay within eight linear brightness levels of its peak along its own path. For a fast shift it must match in at least five visible samples, including the frame before the rise and one after the peak. Even a match passes only three quarters of a positive step after applying the grid limit. An overlapping hold without a match retains the stricter rate.

When the end of a tracked movement enters the blend, [PulseCorrection](Live/PulseCorrection.cs) also checks the original screen position. If a pixel brightens sharply and returns to within eight linear brightness levels of its starting value in one or two samples, that pixel switches back to the stricter rate. If the buffer shows another strong rise just after the expected drop, the filter withdraws the faster rate without extending the hold. This helps keep a new flash from prolonging a bright trail.

This is a brightness heuristic. A flash outside the held pixels can still go undetected. Repeated textures or a moving flash can fool the tracker, and fast or irregular movement can still leave square patches. The colors on the diagnostic maps never grant a faster rate.

## Render a new file

The source build can export a local video to a new MKV. This uses a separate two-pass filter. The Live sliders have no effect on the export.

Use limited-range SDR input and a recent FFmpeg build with `ffprobe.exe`, `-stats_mux_pre`, `fsync`, reference dimensions in `scale`, `lut2` and FFV1. Keep FFprobe beside FFmpeg when using a custom path. Tagged HDR and full-range input are rejected for corrected renders.

```powershell
dotnet run --project EpiGone.VideoLab -- --render "clip.mp4" "render.mkv"
dotnet run --project EpiGone.VideoLab -- --render "clip.mp4" "strict.mkv" --strict
```

Choose an existing folder and a new filename. **Ctrl+C** cancels. The renderer never starts playback. Lossless FFV1 files can be large. Audio tracks are copied when compatible. Subtitles, cover art and additional video tracks are omitted.

| Option | Effect |
| --- | --- |
| `--threshold 0.15` | Change the normal brightness threshold from 0.10. Values from 0 to 1 are accepted. |
| `--strict` | Use a 0.04 threshold and also dim, desaturate and blend the entire video at 25 fps. |
| `--strict --clarity 1` | Reduce strict damping for this export. The strongest setting is 0 and the maximum clarity is 5. |
| `--baseline` | Save an unfiltered re-encode for comparison. |
| `--test-sizes` | Add to any mode to create a new folder containing four files at 5%, 15%, 40% and 100%. The smaller pictures are centered on black. |

Choose normal, strict or baseline rendering. Only normal rendering accepts `--threshold`. With `--test-sizes`, an output called `review.mkv` produces `review-sizes` instead. Smaller pictures can still flash. Disable autoplay before opening a set.

[VideoReader](Rendering/VideoReader.cs) keeps each frame’s presentation time. [CorrectionPlan](Rendering/CorrectionPlan.cs) checks an 8 × 6 grid for brightness and color reversals within 350 ms. [VideoRenderer](Rendering/VideoRenderer.cs) applies the resulting masks at full size. Normal and baseline exports retain variable frame timing with millisecond rounding.

## Build and test

```powershell
dotnet build EpiGone.slnx
dotnet run --file tests/RenderChecks.cs
dotnet run --file tests/LiveChecks.cs
```

[Render checks](../tests/RenderChecks.cs) use the Debug build and generated clips without opening a player. [Live checks](../tests/LiveChecks.cs) use synthetic frames and open test windows on an interactive Windows desktop.

To build the self-contained Windows x64 preview and ZIP, run `dotnet run --file scripts/PackageLive.cs`. The [packaging script](../scripts/PackageLive.cs) writes to `publish` and refuses to overwrite an existing build. The ZIP includes the .NET runtime. FFmpeg is installed separately.
