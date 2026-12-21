using Microsoft.Win32;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;

class EpiGone
{
    const string EpiGoneFileName = "epigone.txt";
    const string EpiGoneInclude = "Include: " + EpiGoneFileName;
    const string LoudMaxPath = @"C:\Program Files\VSTPlugins\LoudMax\LoudMax64.dll";
    static readonly Regex LoudMaxLine = new(
        """^[ \t]*(?<comment>#[ \t]?)?[ \t]*VSTPlugin[ \t]*:[ \t]*Library[ \t]+"(?:[^"\r\n]*[\\/])?(?i:LoudMax64\.dll)"[^\r\n]*""",
        RegexOptions.Multiline);

    bool? isMuted = null;
    string outputDevice = "Speakers";
    ulong revision = 0;
    Dictionary<string, Action<string[]>> commands = new(StringComparer.OrdinalIgnoreCase);

    static void Main()
    {
        var app = new EpiGone();
        app.Run();
    }

    void Run()
    {
        InitializeCommands();

        while (true)
        {
            string? input = Console.ReadLine();
            if (input == null)
                break;

            string[] parts = input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                continue;

            HandleCommand(parts[0], parts[1..]);
        }
    }

    void InitializeCommands()
    {
        commands.Add("switch", ChangeDevice);
        commands.Add("status", ShowStatus);
        commands.Add("apo", ShowApo);
        commands.Add("limiter", SetLimiter);
    }

    void HandleCommand(string name, string[] args)
    {
        if (commands.TryGetValue(name, out var action))
            action(args);
        else
            Console.WriteLine($"Unknown command '{name}'.");
    }

    void ChangeDevice(string[] args)
    {
        if (args.Length != 1)
        {
            Console.WriteLine("Usage: switch <device>");
            return;
        }

        outputDevice = args[0];
        isMuted = null;
        revision++;
        string status = isMuted?.ToString() ?? "Audio status unverified";
        Console.WriteLine($"{outputDevice} (revision {revision}) - {status}");
    }

    void ShowStatus(string[] args)
    {
        if (args.Length != 0)
        {
            Console.WriteLine("Usage: status");
            return;
        }

        string status = isMuted?.ToString() ?? "Audio status unverified";
        Console.WriteLine($"{outputDevice} (revision {revision}) - {status}");
    }

    void ShowApo(string[] args)
    {
        if (args.Length != 0)
        {
            Console.WriteLine("Usage: apo");
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("Run apo in your Windows VM.");
            return;
        }

        try
        {
            CheckApoConfig(GetApoConfigFolder());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.SecurityException)
        {
            Console.WriteLine($"Couldn't access Equalizer APO configuration. {ex.Message}");
        }
    }

    [SupportedOSPlatform("windows")]
    static string? GetApoConfigFolder()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var apo = machine.OpenSubKey(@"SOFTWARE\EqualizerAPO");
        return apo?.GetValue("ConfigPath") as string;
    }

    void SetLimiter(string[] args)
    {
        string? setting = args.FirstOrDefault()?.ToLowerInvariant() switch
        {
            "threshold" => "Thresh",
            "output" => "Output",
            "on" => "on",
            "off" => "off",
            _ => null
        };
        bool toggle = setting is "on" or "off";
        bool valid = toggle ? args.Length == 1 : args.Length == 2
            && decimal.TryParse(args[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)
            && value is >= 0 and <= 1;

        if (setting == null || !valid)
        {
            Console.WriteLine("Usage: limiter <on|off>");
            Console.WriteLine("Usage: limiter <threshold|output> <decimal from 0 to 1>");
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("Run limiter in your Windows VM.");
            return;
        }

        try
        {
            string? folder = GetApoConfigFolder();
            if (string.IsNullOrWhiteSpace(folder) || !File.Exists(Path.Combine(folder, EpiGoneFileName)))
            {
                Console.WriteLine($"Run apo to set up {EpiGoneFileName} first.");
                return;
            }

            UpdateLimiterSetting(Path.Combine(folder, EpiGoneFileName), setting, toggle ? null : args[1]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.SecurityException or DecoderFallbackException)
        {
            Console.WriteLine($"Couldn't update {EpiGoneFileName}. {ex.Message}");
        }
    }

    static void UpdateLimiterSetting(string configFile, string setting, string? value)
    {
        using var file = File.Open(configFile, FileMode.Open, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete);
        using var reader = new StreamReader(file, new UTF8Encoding(false, true));
        string config = reader.ReadToEnd();
        MatchCollection lines = LoudMaxLine.Matches(config);
        if (lines.Count > 1)
        {
            Console.WriteLine($"Found multiple LoudMax entries in {EpiGoneFileName}.");
            return;
        }

        string updated;
        if (lines.Count == 0)
        {
            if (setting == "off")
            {
                Console.WriteLine("LoudMax is off.");
                return;
            }

            if (!File.Exists(LoudMaxPath))
            {
                Console.WriteLine($"LoudMax was not found at {LoudMaxPath}.");
                return;
            }

            string threshold = setting == "Thresh" ? value! : "1";
            string output = setting == "Output" ? value! : "1";
            string newline = config.Contains('\n') && !config.Contains("\r\n") ? "\n" : "\r\n";
            string separator = config.Length > 0 && !config.EndsWith('\n') ? newline : "";
            updated = config + separator
                + $"""VSTPlugin: Library "{LoudMaxPath}" "Thresh" {threshold} "Output" {output} "Fader Link" 0 "ISP Detection" 1"""
                + newline;
        }
        else if (setting == "on")
        {
            Group comment = lines[0].Groups["comment"];
            updated = comment.Success ? config.Remove(comment.Index, comment.Length) : config;
        }
        else if (setting == "off")
        {
            Match line = lines[0];
            updated = line.Groups["comment"].Success ? config : config.Insert(line.Index, "# ");
        }
        else
        {
            Match line = lines[0];
            Group current = Regex.Match(line.Value, $"(?:^|[ \\t])(?:\"{setting}\"|{setting})[ \\t]+(?<value>[^ \\t]+)").Groups["value"];
            if (!current.Success)
            {
                Console.WriteLine($"The LoudMax entry is missing its {setting} value.");
                return;
            }

            int start = line.Index + current.Index;
            updated = config[..start] + value + config[(start + current.Length)..];
        }

        if (updated != config)
        {
            string temporary = configFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, updated, reader.CurrentEncoding);
                File.Replace(temporary, configFile, destinationBackupFileName: null);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        Console.WriteLine(value == null ? $"LoudMax is {setting}." : $"LoudMax {setting} set to {value}.");
    }

    static void CheckApoConfig(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            Console.WriteLine("Equalizer APO config folder wasn't found.");
            return;
        }

        Console.WriteLine($"Equalizer APO config folder is {folder}");

        // TODO: Check for the LoudMax VST2 plug-in and offer the official download if it is missing.
        string epiGoneFile = Path.GetFullPath(Path.Combine(folder, EpiGoneFileName));
        string configFile = Path.Combine(folder, "config.txt");
        bool hasFile = File.Exists(epiGoneFile);
        bool hasConfig = File.Exists(configFile);
        bool hasInclude = hasConfig && HasEpiGoneInclude(File.ReadAllText(configFile), epiGoneFile);

        Console.WriteLine(hasFile
            ? $"Found file: {EpiGoneFileName}"
            : $"Missing file: {EpiGoneFileName}");
        Console.WriteLine(hasInclude
            ? $"config.txt contains '{EpiGoneInclude}'."
            : $"config.txt is missing '{EpiGoneInclude}'.");

        if (!hasFile)
        {
            if (!Confirm($"Create {EpiGoneFileName}?"))
                return;

            using (File.Open(epiGoneFile, FileMode.CreateNew, FileAccess.Write))
            {
                // Start with an empty file. Creating it adds no audio filters.
            }
            Console.WriteLine($"Created {EpiGoneFileName}.");
        }

        if (!hasInclude && Confirm(hasConfig
                ? $"Include {EpiGoneFileName} in config.txt now?"
                : $"Create config.txt and include {EpiGoneFileName} now?"))
        {
            AddEpiGoneInclude(configFile, epiGoneFile);
        }
    }

    static bool Confirm(string question)
    {
        Console.Write($"{question} [y/N] ");
        string? answer = Console.ReadLine()?.Trim();
        return string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase)
            || string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase);
    }

    static bool HasEpiGoneInclude(string config, string epiGoneFile)
    {
        using var reader = new StringReader(config);
        while (reader.ReadLine() is { } line)
        {
            int separator = line.IndexOf(':');
            if (separator < 0 || !line.AsSpan(0, separator).Trim().SequenceEqual("Include"))
                continue;

            string path = line[(separator + 1)..].Trim();
            if (path.Length == 0)
                continue;

            try
            {
                if (Path.GetFullPath(path, Path.GetDirectoryName(epiGoneFile)!)
                    .Equals(epiGoneFile, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch (ArgumentException)
            {
                // Skip malformed include paths.
            }
        }

        return false;
    }

    static void AddEpiGoneInclude(string configFile, string epiGoneFile)
    {
        if (!File.Exists(epiGoneFile))
        {
            Console.WriteLine($"{EpiGoneFileName} is missing. Run apo to create it first.");
            return;
        }

        using var stream = File.Open(configFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var reader = new StreamReader(stream, leaveOpen: true);
        string config = reader.ReadToEnd();
        if (HasEpiGoneInclude(config, epiGoneFile))
        {
            Console.WriteLine($"config.txt already contains '{EpiGoneInclude}'.");
            return;
        }

        int firstLineEnd = config.IndexOf('\n');
        string newline = firstLineEnd < 0 || (firstLineEnd > 0 && config[firstLineEnd - 1] == '\r')
            ? "\r\n"
            : "\n";
        string separator = config.Length > 0 && !config.EndsWith('\n') ? newline : "";

        // Append after the existing filters and reset any scope left by a capture or device block.
        string addition = separator + string.Join(newline,
            "Device: all", "Stage: post-mix", "Channel: all", EpiGoneInclude, "");
        stream.Write(reader.CurrentEncoding.GetBytes(addition));
        stream.Flush();
        Console.WriteLine($"Added '{EpiGoneInclude}' to config.txt.");
    }
}
