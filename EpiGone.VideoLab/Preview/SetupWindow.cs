sealed class SetupWindow : Form
{
    private readonly Label status;
    private readonly Button download, cancel;
    private CancellationTokenSource? active;

    public SetupWindow()
    {
        SuspendLayout();
        Text = "EpiGone Live    /    Test preview";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(440, 318);
        BackColor = Color.FromArgb(25, 30, 36);
        ForeColor = Color.FromArgb(187, 204, 216);
        Label intro = new()
        {
            Bounds = new Rectangle(22, 18, 396, 70),
            Text = "This experimental filter can miss or introduce flashes. It cannot establish viewing safety. " +
                "Start on a still desktop. Moving or closing the window reveals the original picture."
        };
        Label details = new()
        {
            Bounds = new Rectangle(22, 94, 396, 80),
            Text = "Live capture needs a Vulkan graphics driver and FFmpeg. Download the 79 MB FFmpeg 9.1 LGPL " +
                "build from FFmpeg-Builds on GitHub? The app checks the download and saves it under LocalAppData\\EpiGone\\Tools."
        };
        status = new Label
        {
            Bounds = new Rectangle(22, 182, 396, 65), ForeColor = Color.FromArgb(121, 186, 178),
            Text = "The mirror opens stopped. Press Space to start, S for settings and T for click-through."
        };
        cancel = new Button { Text = "Cancel", Bounds = new Rectangle(22, 258, 105, 38), FlatStyle = FlatStyle.Flat };
        cancel.Click += (_, _) => Close();
        CancelButton = cancel;
        download = new Button
        {
            Text = "Download FFmpeg", Bounds = new Rectangle(223, 258, 195, 38),
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(34, 88, 88)
        };
        download.Click += Download;
        Controls.AddRange([intro, details, status, cancel, download]);
        ResumeLayout(true);
    }

    private async void Download(object? sender, EventArgs e)
    {
        download.Enabled = false;
        using CancellationTokenSource stop = new(TimeSpan.FromMinutes(10));
        active = stop;
        status.Text = "Connecting to GitHub…";
        try
        {
            Progress<int> progress = new(percent =>
            {
                if (active == stop)
                    status.Text = percent == 100 ? "Checking and unpacking FFmpeg…" : $"Downloading FFmpeg    {percent}%";
            });
            await PreviewTools.InstallAsync(progress, stop.Token);
            DialogResult = DialogResult.OK;
        }
        catch (OperationCanceledException)
        {
            if (!cancel.Enabled)
                DialogResult = DialogResult.Cancel;
            else
                status.Text = "Download timed out. Check your connection and try again.";
        }
        catch (Exception error) when (error is HttpRequestException or UnauthorizedAccessException or IOException or InvalidDataException)
        {
            status.Text = $"Setup failed. {error.Message}";
        }
        finally
        {
            active = null;
            download.Enabled = true;
            if (!cancel.Enabled)
                DialogResult = DialogResult.Cancel;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (active != null)
        {
            e.Cancel = true;
            cancel.Enabled = false;
            active.Cancel();
        }
        base.OnFormClosing(e);
    }
}
