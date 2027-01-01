#!/usr/bin/env dotnet
#:property PublishAot=false

// From the repository root: dotnet run --file scripts/PackageLive.cs -- [outputDirectory] [packageSource]
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

if (args.Length > 2)
    throw new ArgumentException("Expected [outputDirectory] [packageSource].");

string project = Path.GetFullPath("EpiGone.VideoLab/EpiGone.VideoLab.csproj");
string guide = Path.GetFullPath("packaging/START-HERE.txt");
string version = XDocument.Load(project).Descendants("PropertyGroup")
    .Single(group => (string?)group.Element("AssemblyName") == "EpiGone.Live")
    .Element("Version")?.Value.Trim() ?? "";
if (!Regex.IsMatch(version, @"^\d+\.\d+\.\d+(-[a-zA-Z0-9.-]+)?$"))
    throw new InvalidDataException($"Invalid Live version '{version}'.");
if (!File.Exists(guide))
    throw new FileNotFoundException("Missing the Live startup guide.", guide);

string output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args.Length > 0 ? args[0] : "publish"));
string name = $"EpiGone-Live-{version}-win-x64";
string destination = Path.Combine(output, name);
foreach (string path in new[] { destination, destination + ".zip", destination + ".zip.sha256" })
    if (Path.Exists(path))
        throw new IOException($"Refusing to overwrite {path}. Choose another output directory.");

string buildId = $".live-{Guid.NewGuid():N}";
string work = Path.Combine(output, buildId);
Directory.CreateDirectory(work);
try
{
    string artifacts = Path.Combine(work, "build");
    string published = Path.Combine(work, "published");
    ProcessStartInfo publish = new("dotnet")
    {
        UseShellExecute = false,
        ArgumentList = { "publish", project, "-c", "Release", "-r", "win-x64", "--self-contained", "true",
            "-p:LivePreview=true", "-p:UseSharedCompilation=false", "--artifacts-path", artifacts, "-o", published }
    };
    if (args.Length == 2)
    {
        publish.ArgumentList.Add("--source");
        publish.ArgumentList.Add(args[1]);
        publish.ArgumentList.Add("-p:NuGetAudit=false");
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NUGET_PACKAGES")))
            publish.Environment["NUGET_PACKAGES"] = Path.Combine(work, "packages");
    }
    using Process build = Process.Start(publish) ?? throw new IOException("Cannot start dotnet publish.");
    build.WaitForExit();
    if (build.ExitCode != 0)
        throw new InvalidOperationException($"dotnet publish failed with exit code {build.ExitCode}.");

    // Read the versions used for this binary and the package roots used for its restore.
    string obj = Path.Combine(artifacts, "obj", "EpiGone.VideoLab");
    string manifest = Directory.EnumerateFiles(obj, "EpiGone.Live.deps.json", SearchOption.AllDirectories).Single();
    using JsonDocument deps = JsonDocument.Parse(File.ReadAllText(manifest));
    using JsonDocument assets = JsonDocument.Parse(File.ReadAllText(Path.Combine(obj, "project.assets.json")));
    string target = deps.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
    JsonElement dependencies = deps.RootElement.GetProperty("targets").GetProperty(target)
        .GetProperty($"EpiGone.Live/{version}").GetProperty("dependencies");

    string RuntimePack(string id)
    {
        string packVersion = dependencies.GetProperty($"runtimepack.{id}").GetString()!;
        foreach (JsonProperty folder in assets.RootElement.GetProperty("packageFolders").EnumerateObject())
        {
            string path = Path.Combine(folder.Name, id.ToLowerInvariant(), packVersion);
            if (Directory.Exists(path))
                return path;
        }
        throw new DirectoryNotFoundException($"Cannot locate {id} {packVersion} for its notices.");
    }

    string core = RuntimePack("Microsoft.NETCore.App.Runtime.win-x64");
    string desktop = RuntimePack("Microsoft.WindowsDesktop.App.Runtime.win-x64");
    string stage = Path.Combine(work, name);
    Directory.CreateDirectory(Path.Combine(stage, "Notices"));

    // Explicit entries keep unrelated build output out of the archive.
    using (ZipArchive archive = ZipFile.Open(stage + ".zip", ZipArchiveMode.Create))
    {
        void Include(string source, string entry)
        {
            if (!File.Exists(source) || new FileInfo(source).Length == 0)
                throw new InvalidDataException($"Missing or empty release file: {source}");
            string copy = Path.Combine(stage, entry);
            File.Copy(source, copy);
            ZipArchiveEntry file = archive.CreateEntry(entry);
            file.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using FileStream input = File.OpenRead(copy);
            using Stream compressed = file.Open();
            input.CopyTo(compressed);
        }

        Include(Path.Combine(published, "EpiGone.Live.exe"), "EpiGone.Live.exe");
        Include(guide, "START-HERE.txt");
        Include(Path.GetFullPath("LICENSE"), "LICENSE");
        Include(Path.GetFullPath("NOTICE"), "NOTICE");
        Include(Path.Combine(core, "LICENSE.TXT"), "Notices/DOTNET-LICENSE.txt");
        Include(Path.Combine(core, "THIRD-PARTY-NOTICES.TXT"), "Notices/THIRD-PARTY-NOTICES.txt");
        Include(Path.Combine(desktop, "LICENSE"), "Notices/WINDOWSDESKTOP-LICENSE.txt");
    }
    using (FileStream zip = File.OpenRead(stage + ".zip"))
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(zip));
        File.WriteAllText(stage + ".zip.sha256", $"{hash}  {name}.zip\n");
    }
    Directory.Move(stage, destination);
    File.Move(stage + ".zip", destination + ".zip");
    File.Move(stage + ".zip.sha256", destination + ".zip.sha256");
    Console.WriteLine($"{destination}.zip\n{destination}.zip.sha256\n{destination}");
}
finally
{
    DirectoryInfo scratch = new(work);
    if (scratch.Exists && scratch.Name == buildId && scratch.Parent?.FullName == output &&
        !scratch.Attributes.HasFlag(FileAttributes.ReparsePoint))
        scratch.Delete(recursive: true);
}
