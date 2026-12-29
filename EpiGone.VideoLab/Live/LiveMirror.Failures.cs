using System.Runtime.InteropServices;

sealed partial class LiveMirror
{
    // GDI+ can report invalid drawing inputs as OutOfMemoryException.
    private static bool IsDisplayError(Exception error) =>
        error is ArgumentException or ExternalException or InvalidOperationException or OutOfMemoryException;

    private void StopAfterFailure(string stage, Exception error)
    {
        live = false;
        picture = null;
        failureNotice = "Mirror stopped";
        session?.Cancel();
        bool saved = LogFailure(stage, error);
        RestoreInput();
        failureNotice = $"{stage} stopped   ·   Click-through OFF\n" +
            $"{error.Message}\n" + (saved ? "Details in live.failure.log\n" : "") +
            "Space to retry   ·   S for settings";
        Invalidate();
    }

    // Keep only the latest diagnostic beside this profile. No images or frame dumps.
    private bool LogFailure(string stage, Exception error)
    {
        try
        {
            string path = Path.ChangeExtension(settingsPath, "failure.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path,
                $"{DateTimeOffset.Now:O}  {stage}  {view}\n" +
                $"Client={ClientSize} Picture={pictureBounds} DPI={DeviceDpi} " +
                $"Window={WindowState} Border={FormBorderStyle} ClickThrough={clickThrough}\n" +
                $"Settings={System.Text.Json.JsonSerializer.Serialize(settings)}\n{error}\n");
            return true;
        }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException or
            ArgumentException or OutOfMemoryException)
        {
            // A failed diagnostic must not block recovery.
            return false;
        }
    }
}
