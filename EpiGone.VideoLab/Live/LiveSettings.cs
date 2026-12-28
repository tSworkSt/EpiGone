using System.Text.Json;
using System.Text.Json.Serialization;

sealed record LiveSettings
{
    public const int MinFps = 10, MaxFps = 60;
    public const int StepMs = 40, MaxSteps = 25;
    public const int MaxFeather = AdaptiveGrid.MinSize / 2;
    public static readonly int[] Limits = [320, 480, 640, 800, 960, 1280, 1600, 1920, 2560, 0];
    public static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "epigone", "live.json");

    public int Brightness { get; init; } = 22;
    public int Color { get; init; } = 6;
    public int TargetFps { get; init; } = 25;
    public bool AdaptiveDamping { get; init; }
    public int FeatherPixels { get; init; }
    // Older files stored a 25 fps frame count. Each saved step still means 40 ms.
    [JsonPropertyName("Radius")]
    public int SmoothingSteps { get; init; } = FFmpeg.StrictRadius;
    public int MaxEdge { get; init; } = 960; // Zero preserves native resolution.

    public int BlendRadius()
    {
        if (SmoothingSteps == 0)
            return 0;
        double frames = SmoothingSteps * StepMs * TargetFps / 1000.0;
        return Math.Max(1, (int)Math.Round(frames));
    }

    public int NominalDelayMs() => (int)Math.Round(BlendRadius() * 1000.0 / TargetFps);

    // Roughly one second to cross the selected brightness range at the target FPS.
    public int DampingStep() => Math.Max(1, (int)Math.Round(255 * Brightness / (100.0 * TargetFps)));

    // Scaling reduces the work per frame. The desktop rectangle is independent of this size.
    public Size ProcessingSize(Size source)
    {
        int longest = Math.Max(source.Width, source.Height);
        if (MaxEdge == 0 || longest <= MaxEdge)
            return source;

        double scale = (double)MaxEdge / longest;
        return new Size(Math.Max(1, (int)Math.Round(source.Width * scale)),
                        Math.Max(1, (int)Math.Round(source.Height * scale)));
    }

    private bool IsValid() => Brightness is >= 1 and <= 100 && Color >= 0 && Color <= Brightness &&
        TargetFps is >= MinFps and <= MaxFps && SmoothingSteps is >= 0 and <= MaxSteps &&
        FeatherPixels is >= 0 and <= MaxFeather && Limits.Contains(MaxEdge);

    public static LiveSettings Load(string path)
    {
        if (!File.Exists(path))
            return new LiveSettings();
        try
        {
            LiveSettings? saved = JsonSerializer.Deserialize<LiveSettings>(File.ReadAllText(path));
            if (saved != null && saved.IsValid())
                return saved;
            Console.Error.WriteLine("Invalid live settings. Using defaults.");
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Using default live settings. {error.Message}");
        }
        return new LiveSettings();
    }

    public void Save(string path)
    {
        if (!IsValid())
            throw new InvalidDataException("Live settings are out of range.");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
