using System.Text.Json;
using System.Text.Json.Serialization;

sealed record LiveSettings
{
    public const int MinFps = 10, MaxFps = 60;
    public const int StepMs = 40, MaxSteps = 25;
    public const int MinTransitionMs = 100, MaxTransitionMs = 1000, TransitionStepMs = 50;
    public const int RecommendedLookaheadSteps = 7; // 280 ms, independent of the offline strict blend.
    public const int MaxFeather = AdaptiveGrid.MinSize / 2;
    public static readonly int[] Limits = [320, 480, 640, 800, 960, 1280, 1600, 1920, 2560, 0];
    public static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "epigone", "live.json");

    // New profiles and the Defaults button share one immutable live preset.
    public static LiveSettings Defaults { get; } = new()
    {
        Brightness = 50, Color = 40, TargetFps = 24, MaxEdge = 1920,
        SmoothingSteps = 1, LookaheadSteps = RecommendedLookaheadSteps,
        AdaptiveBlending = true, FollowScrolling = true, PulseCorrection = true,
        AdaptiveDamping = true, TransitionMs = 150, FeatherPixels = 2, BezierFeather = true
    };

    // JSON deserialization uses these values for fields absent from older profiles.
    // Preserve their original behavior, including corrections that used to be opt-in.
    public int Brightness { get; init; } = 22;
    public int Color { get; init; } = 6;
    public int TargetFps { get; init; } = 25;
    public bool AdaptiveBlending { get; init; }
    public bool FollowScrolling { get; init; }
    public bool PulseCorrection { get; init; }
    public bool AdaptiveDamping { get; init; }
    public int TransitionMs { get; init; } = MaxTransitionMs;
    public int FeatherPixels { get; init; }
    public bool BezierFeather { get; init; }
    // Older files stored a 25 fps frame count. Each saved step still means 40 ms.
    [JsonPropertyName("Radius")]
    public int SmoothingSteps { get; init; } = FFmpeg.StrictRadius;
    public int LookaheadSteps { get; init; } = FFmpeg.StrictRadius;
    public int MaxEdge { get; init; } = 960; // Zero preserves native resolution.

    public int SmoothingFrames() => Frames(SmoothingSteps);
    public int LookaheadFrames() => Frames(LookaheadSteps);
    public bool UsesAdaptiveBlending() => AdaptiveBlending && SmoothingSteps > 0;
    public bool UsesPulseCorrection() => PulseCorrection && LookaheadSteps > 0;

    // Both operations can use the same future samples, so only the longer wait matters.
    public int PictureDelayFrames() => Math.Max(SmoothingFrames(), UsesPulseCorrection() ? LookaheadFrames() : 0);

    private int Frames(int steps)
    {
        if (steps == 0)
            return 0;
        double frames = steps * StepMs * TargetFps / 1000.0;
        return Math.Max(1, (int)Math.Round(frames));
    }

    public int NominalDelayMs() => (int)Math.Round(PictureDelayFrames() * 1000.0 / TargetFps);
    public int PulseMapDelayMs() => (int)Math.Round(LookaheadFrames() * 1000.0 / TargetFps);

    // Time to cross the entire shader range. Shorter distances can settle sooner.
    public int DampingStep() => StepFor(TransitionMs);
    public int PulseReleaseStep() => StepFor(1000);
    private int StepFor(int ms)
    {
        double range = 255 * Brightness / 100.0;
        double frames = ms * TargetFps / 1000.0;
        return Math.Max(1, (int)Math.Round(range / frames));
    }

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
        TransitionMs is >= MinTransitionMs and <= MaxTransitionMs && TransitionMs % TransitionStepMs == 0 &&
        LookaheadSteps is >= 0 and <= MaxSteps && FeatherPixels is >= 0 and <= MaxFeather && Limits.Contains(MaxEdge);

    public static LiveSettings Load(string path)
    {
        if (!File.Exists(path))
            return Defaults;
        try
        {
            JsonElement json = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(path));
            LiveSettings? saved = json.Deserialize<LiveSettings>();
            // Older live profiles used one radius on both sides, including when blending was off.
            if (saved != null && !json.TryGetProperty(nameof(LookaheadSteps), out _))
                saved = saved with { LookaheadSteps = saved.SmoothingSteps };
            if (saved != null && saved.IsValid())
                return saved;
            Console.Error.WriteLine("Invalid live settings. Using defaults.");
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Using default live settings. {error.Message}");
        }
        return Defaults;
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
