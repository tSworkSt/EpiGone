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

Position the window and press **Space**. The normal picture automatically [checks for steady movement](#motion-during-a-pulse) with the default settings. All diagnostic views are optional.

| Key with the mirror focused | Action |
| --- | --- |
| Space | Start filtering the region behind the window, or stop and clear the preview |
| T | Toggle click-through after the live picture appears. The lower-left strip shows the recovery shortcut. |
| C | Toggle between the filtered picture and its [correction mask](#correction-mask) |
| B | Open the [Bézier contours](#bézier-contours) or toggle them over the mask |
| P | Toggle the [pulse map](#pulse-map) and the filtered picture |
| V | Toggle [spatial timing](#spatial-timing) for confirmed pulses and the filtered picture |
| O | Toggle [spatial markers](#spatial-overlay) over the filtered picture |
| A | Show only simultaneous events on the overlay, or show all markers again |
| M | Toggle between the filtered picture and the [change map](#change-map) |
| Q | Open the [adaptive grid](#adaptive-grid) or toggle its lines on the change map |
| S or right-click | Open the [live settings](#live-settings) and see the frame rate |
| F11 | Expand to fullscreen or return to the selected window bounds |
| Esc | Stop capture and close the mirror |

Drag the title bar to select the area and resize the edges to change how much is visible. The filtered picture fills the same desktop rectangle at every processing resolution. Moving or resizing clears the old frames and refills the buffer when the window settles. Minimizing suspends capture.

Mouse clicks normally go to the mirror. Press **T** over the live picture to send them to the window underneath. The picture stays opaque. Clicks act immediately on a desktop that can be ahead of the displayed image. Start with a stationary, harmless control.

The lower-left strip shows **ON** or **OFF** and the current shortcut. **Ctrl+Shift+F8** restores input from another app when Windows allows the global shortcut. If the strip shows **Alt+Tab → T**, switch back to EpiGone and press **T**. The local **T** toggle also works while EpiGone has focus. Click-through starts off and resets on a capture restart or diagnostic switch.

Moving, minimizing or closing can reveal the unfiltered desktop. Protected surfaces can appear black. Screenshots and recordings may show the underlying desktop instead of the mirror. No video is saved, and audio is untouched, so it leads the delayed picture. Fullscreen Alt+Tab can briefly expose the original desktop. Win+Shift+S has also been reported to close the mirror. Stop playback before switching apps or using a screen snip.

1. [LiveMirror.cs](Live/LiveMirror.cs) asks [Windows to exclude its own window from capture](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity). It refuses to start if Windows rejects the request.
2. [LiveCapture.cs](Live/LiveCapture.cs) samples only the visible client rectangle at the chosen target FPS, excluding the borders and title bar. It scales large regions before the [GPU shader](Live/Dampen.glsl) and frame buffer. The shader applies the same rule everywhere.
3. The default 40 ms radius at 24 fps blends three frames. The 280 ms pulse lookahead rounds to seven frames, so the center is about 292 ms behind capture. Processing and display take additional time. Slower capture increases the delay.
4. Optional [adaptive blending](#adaptive-blending) restores some detail during gentle motion. [Adaptive grid damping](#adaptive-grid-damping) then limits remaining changes locally. [Pulse correction](#pulse-correction) can slow rises in regions where the detector has seen a matching drop. Space stops FFmpeg and clears all frame history. **Flashes can remain. This is a development preview and cannot establish viewing safety.**

### Windows test preview

If active capture or drawing fails, the mirror tries to stop on a black screen and turn off click-through. Press **Space** to retry or **S** to lower the processing resolution. For a fullscreen issue, first use a static browser page and keep EpiGone's own window size fixed.

The latest failure report is stored beside the live profile at `%USERPROFILE%\.config\epigone\live.failure.log`. It includes the exception and stack, window geometry, click-through state and filter settings. It contains no image data. Review it for local paths before sharing. Unexpected window errors can still show the Windows exception dialog.

The preview opens the stopped mirror directly. Build either Windows x64 executable from the repository root.

```powershell
dotnet publish EpiGone.VideoLab -c Release -r win-x64 --self-contained true -p:LivePreview=true -o publish/Standalone
dotnet publish EpiGone.VideoLab -c Release -r win-x64 --self-contained false -p:LivePreview=true -o publish/Small
```

The first build includes .NET. The small build needs the x64 .NET 10 Desktop Runtime. Both embed the shader and use the same live settings as VideoLab. The normal command-line build retains its original entry point.

The preview uses a configured absolute path from `EPIGONE_FFMPEG` or `ffmpeg.path` if available. Otherwise it offers to download a pinned [FFmpeg 9.1 LGPL shared build](https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/tag/autobuild-2026-11-30-12-45) from GitHub. [PreviewTools.cs](Preview/PreviewTools.cs) checks the SHA-256 digest before unpacking FFmpeg and its license into `%LOCALAPPDATA%\EpiGone\Tools`. No changes to the system PATH are needed. To remove the downloaded tool, close the preview and delete the corresponding version folder.

### Adaptive blending

Press **S**, check **Adaptive blending** and choose **Apply and save**. New profiles start with this option on. It needs a **Smoothing radius** above zero. Try slowly moving a low-contrast window. Compare the same motion with just this box unchecked. Keep the other settings fixed.

[LiveCapture.cs](Live/LiveCapture.cs) reads one current shader-dimmed picture per capture. [FrameWindow.cs](Live/FrameWindow.cs) keeps a fixed number of those pictures and computes the two moving averages in C#. The original center and the blend now come from the same history. A longer pulse lookahead can delay the center without widening the blend.

With both adaptive blending and pulse correction active, FFmpeg sends two pictures per capture, down from three. The second is the raw sample for the detector. With adaptive blending alone, it sends one picture, down from two. This reduces pipe traffic and moves averaging and history storage into the application. High resolutions and long delays can still use substantial memory.

[AdaptiveBlend.cs](Live/AdaptiveBlend.cs) compares each pixel with its previous center sample and with the full blend. Repeated small changes in the same direction gradually restore up to half the difference from the full blend. Stillness and reversals reduce this effect. A single rise and fall from rest cannot activate it. The strongest channel controls all three so they move together.

The experimental detail limit tapers from half to zero between 6% and 16% of the brightness range. A large change immediately restores the full blend at that pixel. With pulse correction enabled, pixels selected for correction keep the full blend through recovery. Low-contrast flashes or patterns during motion can still become more visible. This rule cannot reliably distinguish motion from flashing.

### Follow scrolling

Press **S**, enable **Adaptive blending**, check **Follow scrolling** and choose **Apply and save**. New profiles start with both options on. Compare the same slowly scrolling page with only **Follow scrolling** changed. The mirror can show faster contrast changes in tracked areas, even with grid damping enabled.

Increasing **Smoothing radius** mixes more positions of moving letters. At 30 fps, an 80 ms radius uses two earlier frames, the center and two later frames. Increasing **Pulse lookahead** leaves that five-frame blend intact.

[ScrollTracker.cs](Live/ScrollTracker.cs) compares consecutive shader-dimmed center frames. It searches overlapping areas around 64 × 64 tiles for a unique horizontal or vertical shift of up to 16 processing pixels per sample. Three consistent moves start restoring detail. The contribution ramps up to 3/8 of the difference from the aligned center frame. A duplicate capture can retain the match, then continued stillness fades it out.

The tracker checks all three color channels at each proposed match. Unmatched pixels and pixels held by pulse correction keep their existing filtering. Tracking runs after the grid for the displayed picture and leaves the grid's own history intact. It keeps the same lookahead, pulse timing and FFmpeg streams. It does cost extra CPU time. Fast, diagonal or ambiguous movement can lose the match. Patterns can be misclassified, and the feature cannot establish viewing safety.

### Timing the picture

Use **S** to adjust three different parts of the live picture. All three operate on image data, so a change within one app follows the same rules as switching between apps.

1. **Smoothing radius** sets how much time on each side of the current frame contributes to the picture. Lower it to reduce trails. With the slider off, the shader, pulse correction and grid can still run.
2. **Pulse lookahead** sets the time available to check for a return. It delays the picture only when **Pulse correction** needs more future frames than smoothing already provides. The detector checks returns up to 350 ms from each rise. Longer settings can give earlier warning about a rise that already affects the blend, and can add delay.
3. **Grid transition** sets the approximate time it takes **Adaptive grid damping** to cross the entire brightness range at the target rate. Smaller changes can finish sooner. A shorter setting lets all ordinary changes through faster, including flashes the detector misses.

For a comparison, keep pulse settings fixed and switch between two static tabs with similar backgrounds. Try changing **Grid transition** from 1,000 to 250 ms with the grid enabled. If scrolling still leaves a trail, compare a 200 ms **Smoothing radius** with 80 ms. Watch the picture delay and blend frame count in the panel. These are development comparisons. A clearer picture can make rapid changes more visible.

### Pulse map

Press **P** to inspect brightness pulses. Press it again to return to the picture. This experiment runs separately from the filter and makes no corrections. Switching into or out of this view starts a fresh capture. The map stays black while the buffer fills.

[PulseMap.cs](PulseMap.cs) measures the average linear luminance in each fixed 16 × 16 block of processing pixels before the shader and blend. A rise greater than 0.15 on a 0–1 scale starts a search for a drop greater than 0.15 from that level in the same block. Each decision uses the previous sample, the rise and the number of future samples selected by **Pulse lookahead**. The **P** diagnostic stores regional measurements only. Its colored squares show where the detector triggered. Use **C** to inspect the actual changes to the picture.

| Mark | Meaning |
| --- | --- |
| Red | A matching drop occurred within both the lookahead and the 350 ms pulse window |
| Blue | The full 350 ms window passed without a matching drop |
| Amber | No matching drop was seen, and the lookahead was too short to decide |
| Black | No recent mark, or the buffer is still filling |

Use **S → Pulse lookahead → 480 ms** to see the full window at normal capture rates. With lookahead off, rises can only appear in amber. Decisions appear after the selected lookahead and fade over 400 ms. [PulseMapView.cs](Live/PulseMapView.cs) caps the marker channels at the lower of 56 out of 255 and the brightness setting. The view bypasses the regular frame blend, so the two delays do not add together.

The detector counts samples at the target FPS, as the live blend does. If capture slows, the same window spans more real time. Motion across a block can look like a pulse. A small highlight can disappear in a block average. The map does not evaluate color returns or determine viewing safety.

### Spatial timing

Press **V** with the mirror focused to see how confirmed brightness pulses line up across cells. Press **V** again to return to the picture. **P** opens the original pulse map. Each switch starts a fresh capture. Both maps use the same lookahead and 400 ms fade. **V** needs a nonzero pulse lookahead, even if pulse correction is off.

| Color in V | What happened |
| --- | --- |
| Cyan | Both the rise and the drop traveled along three neighboring cells. Cyan marks the newest cell. |
| Amber | All four cells in a 2 × 2 square brightened on the same sample and returned within one sample of each other. |
| Violet | The cell matched both patterns on this sample. |
| Gray | A pulse was confirmed, but the timing evidence was inconclusive. The first two cells of a moving pattern can appear gray. |
| Black | No recent confirmed pulse, the buffer is filling, or lookahead is off. |

[PulseTiming.cs](Live/PulseTiming.cs) compares recent pulse durations along horizontal, vertical and diagonal lines. At 24 fps it allows one to four samples per step between cells. The two rise intervals, the two return intervals and neighboring pulse durations must each agree within one sample. If a pair of cells both triggered at the earlier rise, the map rejects that step to avoid mistaking repeated flashes for travel. The history contains one byte per cell per sample. The standalone map and the spatial overlay build this history only while active. Neither adds any frames of delay.

A bright object crossing a dark background can trigger the detector as it enters and leaves each cell. A moving flash can produce the same cyan trail. A small stationary flash can stay gray if it covers only one row. The colors describe timing only. They never change correction strength. Use **C** to inspect the combined correction on the filtered picture.

### Spatial overlay

Press **O** to see small corner marks over the filtered picture. Press **A** to focus on cells that changed together. Amber shows simultaneous changes and violet adds evidence of travel. Press **A** again to restore the other colors, or **O** to close the overlay. Switching between these views and the ordinary picture keeps capture and correction running.

The overlay needs **Pulse correction** and nonzero **Pulse lookahead**. It uses the detector that already drives the delayed picture. [PulseOverlay.cs](Live/PulseOverlay.cs) draws a cell's latest mark from the confirmed rise until the qualifying drop. It leaves out the earlier blend, the recovery and the standalone map's 400 ms fade. It draws on a copy, so markers cannot enter filter history. The markers themselves can introduce visible changes.

Amber describes timing. A steadily lit object moving 32 processing pixels between samples can cross two 16-pixel columns at once and satisfy the same rule as a flash. **A** helps check which part of the picture moved when that happened. **C** separately shows how much the filter changed the picture.

### Pulse correction

Press **S**, set **Pulse lookahead** to a nonzero duration, check **Pulse correction** and choose **Apply and save**. The option starts enabled on new profiles and works with or without adaptive grid damping. Turning lookahead off disables the correction and keeps your preference. **P** remains an independent diagnostic.

[PulseCorrection.cs](Live/PulseCorrection.cs) measures the newest raw sample on every capture, including while the picture history fills. Once the first delayed picture is ready, correction uses the pulse marks for its center. Both paths share the longer of the required waits. Sending the additional raw picture and measuring it can lower the received frame rate.

Only a confirmed rise and return triggers a new correction. If the blend already includes that rise and the return is visible in the buffer, correction starts on the early part of the blend. The **P** map still marks the actual rise. Extra buffered samples never extend the allowed time between a rise and its return.

Inside a confirmed **16 × 16** cell, the filter compares each pixel's linear luminance before the rise, at its brightest point during the pulse and at the cell's first qualifying drop. It checks intermediate frames because a flash can move across a cell without causing another rise in the cell average. If a second pulse starts in the same cell, the filter handles that interval separately and resumes tracking the first pulse when the second ends.

The filter selects a pixel if it brightened and then dimmed. A rise of at least 38 levels on the 0–255 linear scale also counts even if that pixel is still bright. This covers cases where one part of a flash returns later than the rest. A strong lasting change may therefore still be slowed.

Each selected pixel keeps its own timing across the lead-in, pulse, smoothing tail and recovery. Overlapping pulses extend the hold only where they overlap. By default the filter passes half of a positive channel step, rounded down. With grid damping enabled, it caps the step at the original one-second grid rate before halving it. A repeated level on a falling tail cannot start a second rise. After the tail, a pixel that has caught up in all three channels can follow new motion. Adaptive blending and scrolling use the same pixel decisions.

This costs one byte per processing pixel for each of the delayed samples plus the current and preceding samples, and one byte per pixel for the countdown. At 1920 × 1080 with a seven-frame delay, that adds about 20 MiB. The history is reused in memory. Turning off pulse correction removes this extra storage.

A rapid camera cut can still look like a pulse. Motion that brightens and then dims inside a detected cell can also be selected. A small flash can escape detection if the cell average changes too little. Subtle changes can disappear when pixel luminance is rounded to a byte. The separate adaptive grid can still leave square trails. The first picture has no earlier reference, and a return outside the buffer cannot trigger early correction.

### Motion during a pulse

The normal picture checks for steady movement when pulse correction is active and the adaptive grid allows a faster transition than the one-second pulse limit. [PulseMotion.cs](Live/PulseMotion.cs) uses the buffered luminance samples. No additional capture or lookahead is needed.

For a confirmed pulse lasting at least three samples, the filter tests 36 positions around the cell. It looks for a displacement of less than eight processing pixels per sample along a horizontal, vertical or diagonal line. The error on the preceding and following pictures must each drop by at least 75% compared with a stationary patch.

For each selected pixel, the filter follows that path from before the rise through the drop and any available smoothing samples that can affect it. If the level stays within eight linear brightness levels of the peak, the pixel can advance by three quarters of its positive step, capped at the grid rate before scaling. An overlapping hold without a match retains the stricter rate. The pixel keeps its smoothing and recovery.

This is a brightness heuristic. Repeated textures or a moving flash can fool it, so some changes can become more visible. Fast or irregular motion can still leave square patches. The colors on the diagnostic maps never grant a faster rate.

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

Each measurement includes two extra samples on every side where available. This lets neighboring squares pick up a detail crossing their boundary. The drawn tiles still partition the image without overlap. Splits linger for 300 ms after the last trigger.

### Adaptive grid damping

Press **S**, check **Adaptive grid damping**, then choose **Apply and save**. Watch the filtered picture. If the diagnostic map is open, press **M** to return. **Q** only controls the diagnostic grid.

[AdaptiveDamping.cs](Live/AdaptiveDamping.cs) uses the same subdivision rules as the diagnostic view. It measures consecutive frames **after** the shader and blend. It accounts for the brightness slider when measuring, so a dim setting can still pick out a small moving edge. The raw map can show different tile boundaries.

The first filtered frame sets the starting picture. For each later frame, each tile finds the largest remaining difference between the target and displayed blue, green or red values. That difference sets the pace for all pixels in the tile. Unchanged pixels stay put. A brief change can reverse before it reaches full strength, while a lasting change keeps advancing until it settles.

The grid divides the selected brightness range by the number of frames in **Grid transition**, rounding to at least one level per frame. At 22% and 25 fps, 1,000 ms gives two levels per channel per frame, and 250 ms gives nine. Damping adds CPU work and can cause motion trails or visible tile edges. It works even when the frame blend is off. Moving the mirror, changing settings or switching between the picture and the map restarts the history.

At 22% and 60 fps the limit is one level. Every changed channel then takes exactly one step toward its target, whatever the tile shape. VideoLab skips the grid in this case. For larger steps, it measures blocks of pixels in parallel, then processes 64-row bands in parallel. Each band can still read changes on both sides of its boundary. The **Q** diagnostic remains available at every setting.

### Feathering tile edges

In **S** settings, enable **Adaptive grid damping**, set **Feather width** to 1–4 px, then choose **Apply and save**. Start at 4 px to see the widest transition. Set it to **Off** to compare with the original filter. The width is measured at the processing resolution. At a one-level step every changing channel already moves by the smallest possible amount, so the slider is disabled and keeps its saved value.

[DampingFeather.cs](Live/DampingFeather.cs) records each tile's peak on a grid of 8 × 8 cells. Once all bands finish measuring, each shared edge takes the stronger damping of its two neighbors. Corners use all four neighbors. A cubic smoothstep fades that extra damping toward the interior. Four pixels reach halfway across the smallest tile.

The filter changes how quickly a pixel approaches its own target. Stationary pixels keep their color. A moving edge may leave a slightly wider trail, and the extra pass costs CPU time. **C** shows the actual correction after feathering and rounding.

### Bézier feathering

With **Adaptive grid damping** on and **Feather width** set to 1–4 px, check **Bézier feathering** and choose **Apply and save**. Uncheck just that box to compare with smoothstep alone. The option starts enabled on new profiles and stays inactive whenever the width slider is disabled or set to **Off**.

[ContourFeather.cs](Live/ContourFeather.cs) compares the incoming picture with the last displayed picture. It traces cells where at least one channel still needs more than a single allowed step. It uses the same straight segments and Bézier turns as **B**, with a smoothstep falloff across the selected width. Where contours overlap, the strongest limit wins. The filter keeps any stronger limit already set by the grid.

The extra pass can slow small changes near a moving edge and costs CPU time. A uniform change has no internal contours. The **B** view outlines the final correction, which can extend beyond the cells that triggered this pass.

### Correction mask

Press **C** with the mirror focused. Lighter gray means a larger change from the original full blend. Black means the picture matches that blend at the pixel. If the title says **Damping off**, press **S** and enable [adaptive blending](#adaptive-blending), **Adaptive grid damping** or [pulse correction](#pulse-correction). The mask shows their combined effect. To isolate one option, leave the other two off.

The **M** map measures changes in the desktop input. The **C** mask compares two versions of the same frame after the shader and blend. [CorrectionMask.cs](CorrectionMask.cs) measures the largest absolute difference across the blue, green and red channels before and after the enabled corrections. For example, if a channel needs to rise by 20 levels and advances by 4, its remaining difference is 16 levels.

[CorrectionMaskView.cs](Live/CorrectionMaskView.cs) scales the result to the selected brightness range and caps the displayed gray at 56 out of 255 or the brightness limit, whichever is lower. The first frame starts black. As the picture catches up, the marks disappear without a separate fade. Press **C** again to return to the picture without restarting capture. Switching to or from the raw **M** and **Q** views still resets the buffer.

### Bézier contours

Press **B** for dim cyan outlines around corrected parts of the grayscale mask. Press **B** again for the plain mask or **C** for the filtered picture. Moving between these three views keeps the same capture session and damping history. **B** only controls the diagnostic view. The [Bézier feathering](#bézier-feathering) setting controls the filter independently.

[MaskContours.cs](Live/MaskContours.cs) divides the mask into small cells. A single corrected pixel activates its cell. Cells start at 4 × 4 processing pixels and grow in even increments to keep the longest side at or below 256 cells. Nearby details can merge at this scale. The grayscale layer retains the original per-pixel measurements.

At each junction, marching squares checks which of the four adjacent cells are active. Straight segments and cubic Bézier turns trace the boundary, including holes. Cells touching only at a corner get separate turns. The 16 possible patterns are drawn once and reused while the view is open. The outlines follow the current frame and can shift as cells turn on and off.

### Live settings

Press **S** or right-click the mirror. Adjust the sliders, then choose **Apply and save**. The app saves the values in `%USERPROFILE%\.config\epigone\live.json` and restarts the live buffer once if the values changed. Closing the settings window discards unapplied changes. Existing profiles keep their saved values. To use the current preset, click **Defaults** and then **Apply and save**. These settings affect only live mode.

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

The settings window shows the proposed processing dimensions and the rate of frames reaching the window. Target FPS sets the requested capture rate. The actual rate depends on capture, filtering and drawing. For normal use, run `dotnet run -c Release --project EpiGone.VideoLab -- --live` from the repository root to enable compiler optimizations. If the rate stays below your target, try a lower processing resolution. The image may look softer. The selected desktop area stays the same.

**Smoothing radius** and **Pulse lookahead** each run from Off to 1,000 ms in 40 ms steps. Older profiles retain their saved durations. The old history value now sets both sides of the blend, so pictures can change for previously unequal durations. Profiles with only a radius use that value for both sliders. The obsolete foreground-window preference is ignored. Profiles without a grid transition keep the older one-second setting.

The **red range** marks lookahead below the 280 ms live preset. At 24 fps, even the default covers only seven future frames. A return later in the 350 ms search interval can still be missed. You can save any value in that range. The recommendation is a tuning reference and does not establish viewing safety.

[LiveSettings.cs](Live/LiveSettings.cs) rounds each duration to whole frames at the target rate, with a minimum of one for a nonzero duration. At 25 fps, 480 ms means 12 frames. At 60 fps, 40 ms rounds to 2 frames, about 33 ms. The displayed picture delay excludes capture overhead, processing, display time and the time it takes the grid to settle. If capture slows down, the same number of frames spans more time.

Fixed blending uses [FFmpeg.cs](FFmpeg.cs). Adaptive blending uses [FrameWindow.cs](Live/FrameWindow.cs). Both apply two moving averages of length `radius + 1`, rounding each pass to bytes. The center gets the greatest weight. At 25 fps with an 80 ms radius and 480 ms pulse lookahead, enabling pulse correction delays the picture by 12 frames total and keeps the blend at five frames. With correction off, the same blend needs two frames of delay. **M** and **Q** bypass both operations. **P** uses only pulse lookahead.

To check the live path on an interactive Windows desktop, run `dotnet run --file tests/LiveChecks.cs` from the repository root. It uses synthetic frames, controlled windows and a temporary settings file to check capture exclusion, damping, feathered edges and corners, native and scaled alignment, diagnostic views, sliders, frame reporting, persistence, reset and shutdown.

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
