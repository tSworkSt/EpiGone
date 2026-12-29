# EpiGone

A program designed to (hopefully and in the future) provide people with high sensitivity to flashes, spikes, and rough transitions finally use their computers to the full extent. Originally supposed to be a project for my friend, but now—I believe it can be useful to a much wider variety of people. 💚

I wish I could actually get this program through clinical trials or whatever works. Also, completely free! (But not free for corporations to steal my idea and code)

[Read the anonymous reviews](REVIEWS.txt) - The written review for the current preview is still pending.

> **Vibe-coded with love :3** I designed the architecture and worked on the code with OpenAI Codex. Codex wrote most of the implementation.
>
> Codex drafted the review link and status, the project overview below, the “Get started” section, and the full VideoLab README.

A Windows prototype for controlling loud audio and reducing brief brightness and color changes in local videos. The two parts currently run as separate .NET 10 console projects.

| Project | What works today |
| --- | --- |
| [EpiGone](EpiGone/Program.cs) | Controls a LoudMax limiter through Equalizer APO. |
| [VideoLab](EpiGone.VideoLab/README.md) | Scans a video, renders corrected MKVs or filters the desktop region behind a movable window. |

## Get started

Install the .NET 10 SDK on Windows. From the repository root, build both projects with `dotnet build EpiGone.slnx`.

### Video analysis and rendering

Install a recent FFmpeg build with FFprobe, `-stats_mux_pre`, `fsync`, `scale` with reference dimensions, `lut2` and FFV1 support. Put `ffmpeg.exe` on your PATH or set `EPIGONE_FFMPEG` to its full path. The first command analyzes a four-second demo in memory. The second scans a local clip. The last two render separate files with standard and maximum damping.

```powershell
dotnet run --project EpiGone.VideoLab
dotnet run --project EpiGone.VideoLab -- "clip.mp4" --threshold 0.15
dotnet run --project EpiGone.VideoLab -- --render "clip.mp4" "render.mkv"
dotnet run --project EpiGone.VideoLab -- --render "clip.mp4" "strict.mkv" --strict
```

The scanner measures brightness in four regions. It looks for a sudden rise followed by a drop within 350 ms. Small patches and changes in color can go undetected. A scan cannot establish viewing safety.

The renderer checks 48 regions in a first pass. It dims brief peaks and reduces saturation around rapid color reversals in a second pass. Append `--baseline` for the unfiltered version. FFV1 files can be large.

[Strict mode](EpiGone.VideoLab/README.md#maximum-damping) starts at clarity 0. It also darkens, desaturates and blends the entire video at 25 fps, including lasting cuts. Clarity stays fixed unless you choose a different level for a new render.

**Corrected videos can still contain flashes and the filter can introduce new changes.** See [the render notes](EpiGone.VideoLab/README.md#render-a-new-file) for supported formats, limitations and verification.

Run `dotnet run --project EpiGone.VideoLab -- --live` for the experimental [live region](EpiGone.VideoLab/README.md#live-desktop-mirror). Position and resize the window over the area you want to filter. Space starts or stops capture and Esc exits. Press **S** or right-click for [live settings](EpiGone.VideoLab/README.md#live-settings). New profiles use [adaptive grid damping](EpiGone.VideoLab/README.md#adaptive-grid-damping) to limit changes locally after the shader and frame blend.

[Pulse correction](EpiGone.VideoLab/README.md#pulse-correction) starts enabled for new profiles. It slows local brightness rises when a drop is already visible in the lookahead window. Press **C** to inspect the combined [correction mask](EpiGone.VideoLab/README.md#correction-mask). **B** toggles cyan [Bézier contours](EpiGone.VideoLab/README.md#bézier-contours) around corrected areas.

Press **P** for the [pulse map](EpiGone.VideoLab/README.md#pulse-map). It uses lookahead to classify local brightness rises without changing the filter. **M** toggles the [change map](EpiGone.VideoLab/README.md#change-map) for inspecting local brightness and color changes in the input. **Q** shows the [adaptive grid](EpiGone.VideoLab/README.md#adaptive-grid) over that map.

### Audio limiter

Install Equalizer APO and the LoudMax VST2 plugin. When adding a new limiter entry, EpiGone expects `C:\Program Files\VSTPlugins\LoudMax\LoudMax64.dll`.

Run `dotnet run --project EpiGone`. Enter `apo` to check the configuration. It asks before creating `epigone.txt` or including it in Equalizer APO's `config.txt`. Once configured, limiter commands edit the active configuration.

| Command | Action |
| --- | --- |
| `limiter on` or `limiter off` | Enable or disable LoudMax |
| `limiter threshold 0.8` | Set the normalized threshold |
| `limiter output 0.9` | Set the normalized output |

Both controls accept values from 0 to 1 with a decimal point.

## License

EpiGone is licensed under the [Apache License 2.0](LICENSE).

Community contributions, modifications, and improvements are welcome.

Copyright © 2026 tSworkSt.