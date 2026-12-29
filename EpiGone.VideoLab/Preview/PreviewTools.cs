using System.IO.Compression;
using System.Security.Cryptography;

// Pin one Windows x64 LGPL build with gdigrab, tmix and libplacebo.
static class PreviewTools
{
    private const string Build = "ffmpeg-n9.1-7-gb19b76de55-win64-lgpl-shared-9.1";
    private const string Url = "https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/" +
        "autobuild-2026-11-30-12-45/" + Build + ".zip";
    private const string Sha256 = "6a8af335105d39a89a4314b03d913e5e2d37a54301ba3c88e9d4a02b04fdced7";
    private const long Size = 82792900;
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EpiGone", "Tools");
    public static string Executable => Path.Combine(Root, Build, "ffmpeg.exe");

    public static async Task InstallAsync(IProgress<int> progress, CancellationToken stop)
    {
        // Publish the folder only after the download, checksum and extraction all succeed.
        string staging = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".tmp");
        Directory.CreateDirectory(staging);
        try
        {
            string zip = Path.Combine(staging, "download.zip");
            using HttpClient client = new();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("EpiGone-Live/0.1");
            using Stream network = await client.GetStreamAsync(Url, stop);
            await using (FileStream file = new(zip, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, true))
            {
                byte[] buffer = new byte[81920];
                int count;
                while ((count = await network.ReadAsync(buffer, stop)) != 0)
                {
                    if (file.Position + count > Size)
                        throw new InvalidDataException("Unexpected FFmpeg download size.");
                    await file.WriteAsync(buffer.AsMemory(0, count), stop);
                    progress.Report((int)(file.Position * 100 / Size));
                }
                file.Position = 0;
                byte[] digest = await SHA256.HashDataAsync(file, stop);
                if (!digest.AsSpan().SequenceEqual(Convert.FromHexString(Sha256)))
                    throw new InvalidDataException("The FFmpeg download failed verification.");
            }
            await Task.Run(() => Extract(zip, staging, stop), stop);
            File.Delete(zip);
            stop.ThrowIfCancellationRequested();
            Directory.Move(staging, Path.Combine(Root, Build));
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private static void Extract(string zip, string folder, CancellationToken stop)
    {
        using ZipArchive archive = ZipFile.OpenRead(zip);
        string[] files = ["LICENSE.txt", "bin/ffmpeg.exe", "bin/avcodec-63.dll", "bin/avdevice-63.dll",
            "bin/avfilter-12.dll", "bin/avformat-63.dll", "bin/avutil-61.dll", "bin/swresample-7.dll", "bin/swscale-10.dll"];
        foreach (string file in files)
        {
            stop.ThrowIfCancellationRequested();
            ZipArchiveEntry entry = archive.GetEntry($"{Build}/{file}")
                ?? throw new InvalidDataException("The FFmpeg archive is incomplete.");
            entry.ExtractToFile(Path.Combine(folder, Path.GetFileName(file)));
        }
    }
}
