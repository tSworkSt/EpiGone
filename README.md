# EpiGone

A Windows prototype for controlling loud audio and finding short changes in video brightness. The two parts currently run as separate .NET 10 console projects.

| Project | What works today |
| --- | --- |
| [EpiGone](EpiGone/Program.cs) | Controls a LoudMax limiter through Equalizer APO. |
| [VideoLab](EpiGone.VideoLab/README.md) | Scans a local video for brightness pulses and reports their timestamps. |

## Get started

Install the .NET 10 SDK on Windows. From the repository root, build both projects with `dotnet build EpiGone.slnx`.

### Video analysis

Install a recent FFmpeg build with `-stats_mux_pre` support. Put `ffmpeg.exe` on your PATH or set `EPIGONE_FFMPEG` to its full path. The first command analyzes a four-second demo in memory. The second scans a local clip.

```powershell
dotnet run --project EpiGone.VideoLab
dotnet run --project EpiGone.VideoLab -- "clip.mp4" --threshold 0.15
```

VideoLab measures brightness in four regions. It looks for a sudden rise followed by a drop within 350 ms. It reports measurements without displaying or modifying the video. Small patches and changes in color can go undetected. A scan cannot establish viewing safety. Live capture and visual correction are future work.

### Audio limiter

Install Equalizer APO and the LoudMax VST2 plugin. When adding a new limiter entry, EpiGone expects `C:\Program Files\VSTPlugins\LoudMax\LoudMax64.dll`.

Run `dotnet run --project EpiGone`. Enter `apo` to check the configuration. It asks before creating `epigone.txt` or including it in Equalizer APO's `config.txt`. Once configured, limiter commands edit the active configuration.

| Command | Action |
| --- | --- |
| `limiter on` or `limiter off` | Enable or disable LoudMax |
| `limiter threshold 0.8` | Set the normalized threshold |
| `limiter output 0.9` | Set the normalized output |

Both controls accept values from 0 to 1 with a decimal point.

## Credits

> **Vibe-coded with love :3** I designed the architecture and worked on the code with OpenAI Codex. Codex wrote most of the implementation.
>
> Codex drafted this entire README and the full VideoLab README.
