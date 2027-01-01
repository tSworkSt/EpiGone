# EpiGone

A program designed to (hopefully and in the future) provide people with high sensitivity to flashes, spikes, and rough transitions an ability to finally use their computers to the full extent. Originally supposed to be a project for my friend, but now—I believe it can be useful to a much wider variety of people. 💚

I wish I could actually get this program through clinical trials or whatever works. Also, completely free! (But not free for corporations to steal my idea and code)

[Read the anonymous reviews, including Preview 5.6](REVIEWS.txt)

> **Vibe-coded with love :3** I designed the architecture and worked on the code with OpenAI Codex. The generated code is reviewed by me, too :D
>
> Codex drafted the project overview below, the “Get started” section, and the VideoLab README.

**EpiGone Live** filters the part of your desktop behind a movable window. It dims the picture, smooths movement and looks ahead for brief brightness spikes. The rest of the desktop and your audio stay unchanged.

**Flashes can still get through, and filtering can introduce new changes.** Moving, minimizing or closing the window can expose the original picture. Start on a still desktop and pause playback before switching apps.

## Get started

For the Windows x64 preview, check [Releases](https://github.com/tSworkSt/EpiGone/releases). Extract the Live ZIP and open `EpiGone.Live.exe`. You’ll need Windows 10 version 2004 or newer, an SDR display and a Vulkan-capable graphics driver. The preview can help set up FFmpeg.

1. Position the stopped window over the area you want to filter.
2. Press **Space** to start or stop. Press **S** for settings and **F11** for fullscreen.
3. Press **T** to click through the picture. The lower-left corner shows how to regain control. Clicks take effect immediately, even when the picture lags.

To run from source, install the .NET 10 SDK, [set up FFmpeg](EpiGone.VideoLab/README.md#local-ffmpeg-setup) and run this from the repository root.

```powershell
dotnet run -c Release --project EpiGone.VideoLab
```

See the [VideoLab guide](EpiGone.VideoLab/README.md) for settings, troubleshooting and developer tools. To save a filtered copy of a video, use the separate [MKV renderer](EpiGone.VideoLab/README.md#render-a-new-file).

### Audio limiter

Audio limiting is planned for a future version of EpiGone Live. For now, the [audio tool](EpiGone/Program.cs) runs separately. It requires Equalizer APO and the LoudMax VST2 plugin at `C:\Program Files\VSTPlugins\LoudMax\LoudMax64.dll` for a new entry.

Run `dotnet run --project EpiGone` and enter `apo`. The tool asks before creating `epigone.txt` or including it in Equalizer APO’s `config.txt`. Limiter commands edit the active configuration.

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
