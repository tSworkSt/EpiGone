// Only the double-clickable preview uses this entry point. The CLI keeps Program.cs.
static class PreviewProgram
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            MessageBox.Show("EpiGone needs Windows 10 version 2004 or later.", "EpiGone Live");
            return;
        }

        string tool = FFmpeg.FindExecutable();
        if (!Path.IsPathFullyQualified(tool) || !File.Exists(tool))
        {
            tool = PreviewTools.Executable;
            if (!File.Exists(tool))
            {
                using SetupWindow setup = new();
                if (setup.ShowDialog() != DialogResult.OK)
                    return;
            }
        }
        // This change is private to the preview process. No system PATH changes.
        Environment.SetEnvironmentVariable("EPIGONE_FFMPEG", tool);
        using LiveMirror mirror = new();
        Application.Run(mirror);
    }
}
