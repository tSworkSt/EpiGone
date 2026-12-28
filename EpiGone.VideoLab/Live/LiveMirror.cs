using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

sealed class LiveMirror : Form
{
    private enum View { Picture, Changes, Grid, Mask }

    private const uint ExcludeFromCapture = 0x11;
    private const string LiveTitle = "EpiGone  /  Live region     •     C   Mask     •     M   Map     •     Q   Grid     •     S   Settings";
    private const string MapTitle = "Change map   /   Q   Show grid     •     M   Live     •     Amber +   Cyan −   Violet color";
    private const string GridTitle = "Adaptive grid   /   Q   Hide grid     •     M   Live     •     Amber +   Cyan −   Violet color";
    private readonly string settingsPath;
    private LiveSettings settings;
    private LiveSettingsForm? settingsForm;
    private Bitmap? picture;
    private Rectangle pictureBounds;
    private Rectangle windowedBounds;
    private CancellationTokenSource? session;
    private bool live, dragging, closing;
    private volatile View view;
    private bool ShowingChanges => view is View.Changes or View.Grid;
    private ChangeMapView? activeMap;
    private string status = "Stopped   •   Position this window over the area to filter";

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);

    public static void Run()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            throw new InvalidDataException("Live capture needs Windows 10 version 2004 or newer.");

        // VideoLab's console entry point is asynchronous. WinForms needs its own STA message loop.
        Thread ui = new(() =>
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            using LiveMirror mirror = new();
            Application.Run(mirror);
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
    }

    internal LiveMirror(string? settingsPath = null)
    {
        this.settingsPath = settingsPath ?? LiveSettings.DefaultPath;
        settings = LiveSettings.Load(this.settingsPath);
        Text = LiveTitle;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(800, 500);
        MinimumSize = new Size(180, 120);
        BackColor = Color.Black;
        ForeColor = Color.FromArgb(124, 139, 148);
        DoubleBuffered = true;
        TopMost = true;
        ResizeRedraw = true;

        ResizeBegin += (_, _) => dragging = true;
        LocationChanged += (_, _) => RefreshCapture();
        Resize += (_, _) =>
        {
            settingsForm?.UpdateSummary();
            RefreshCapture();
        };
        MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
                OpenSettings();
        };
        ResizeEnd += (_, _) =>
        {
            dragging = false;
            if (session == null)
                RefreshCapture();
        };
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        switch (e.KeyCode)
        {
            case Keys.Escape:
                Close();
                break;
            case Keys.S:
                OpenSettings();
                break;
            case Keys.C:
                SelectView(view == View.Mask ? View.Picture : View.Mask);
                break;
            case Keys.M:
                SelectView(ShowingChanges ? View.Picture : View.Changes);
                break;
            case Keys.Q:
                SelectView(view == View.Grid ? View.Changes : View.Grid);
                break;
            case Keys.Space:
                live = !live;
                status = "Stopped";
                RefreshCapture();
                break;
            case Keys.F11:
                if (FormBorderStyle == FormBorderStyle.None)
                {
                    FormBorderStyle = FormBorderStyle.Sizable;
                    Bounds = windowedBounds;
                }
                else
                {
                    windowedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                    WindowState = FormWindowState.Normal;
                    FormBorderStyle = FormBorderStyle.None;
                    Bounds = Screen.FromControl(this).Bounds;
                }
                break;
        }
    }

    private void SelectView(View next)
    {
        bool wasRaw = ShowingChanges;
        view = next;
        UpdateTitle();

        // Only crossing between the raw and filtered pipelines requires a new FFmpeg session.
        if (wasRaw != ShowingChanges)
        {
            RefreshCapture();
            return;
        }
        if (activeMap != null)
            activeMap.ShowGrid = view == View.Grid;
        Invalidate();
    }

    private void UpdateTitle()
    {
        Text = view switch
        {
            View.Changes => MapTitle,
            View.Grid => GridTitle,
            View.Mask when !settings.AdaptiveDamping =>
                "Correction mask   /   Damping off     •     S   Enable adaptive grid damping     •     C   Live",
            View.Mask => "Correction mask   /   C   Live     •     Black   None     •     Lighter   More damping",
            _ => LiveTitle
        };
    }

    private void OpenSettings()
    {
        if (settingsForm != null)
        {
            settingsForm.Activate();
            return;
        }

        LiveSettingsForm panel = new(settings, ApplySettings);
        if (!SetWindowDisplayAffinity(panel.Handle, ExcludeFromCapture))
        {
            panel.Dispose();
            status = "Windows could not exclude the settings from capture.";
            live = false;
            RefreshCapture();
            return;
        }

        Rectangle area = Screen.FromControl(this).WorkingArea;
        int x = Right + panel.Width + 10 <= area.Right ? Right + 10 : Left - panel.Width - 10;
        panel.Location = new Point(Math.Max(area.Left, Math.Min(area.Right - panel.Width, x)),
            Math.Max(area.Top, Math.Min(area.Bottom - panel.Height, Top)));
        settingsForm = panel;
        panel.FormClosed += (_, _) => settingsForm = null;
        panel.Show(this);
    }

    private void ApplySettings(LiveSettings next)
    {
        next.Save(settingsPath);
        if (settings == next)
            return;
        settings = next;
        UpdateTitle();
        RefreshCapture();
    }

    // gdigrab fixes the rectangle when it starts. Never mix buffered frames from two locations.
    private void RefreshCapture()
    {
        Invalidate();
        if (session != null)
            session.Cancel();
        else if (live && !dragging && WindowState != FormWindowState.Minimized)
            _ = CaptureAsync();
    }

    private async Task CaptureAsync()
    {
        using CancellationTokenSource stop = new();
        session = stop;
        status = ShowingChanges ? "Starting the change map…" : "Filling the frame buffer…";
        try
        {
            // Coalesce move/resize events from snapping, maximizing and DPI changes.
            await Task.Delay(150, stop.Token);
            Rectangle client = RectangleToScreen(ClientRectangle);
            Rectangle source = Rectangle.Intersect(client, SystemInformation.VirtualScreen);
            if (source.Width <= 0 || source.Height <= 0)
                return;
            if (!SetWindowDisplayAffinity(Handle, ExcludeFromCapture))
                throw new InvalidOperationException("Windows could not exclude the mirror from capture.");

            // A capture and its bitmap must always use the same settings, even during cancellation.
            LiveSettings current = settings;
            Size size = current.ProcessingSize(source.Size);
            ChangeMapView? map = ShowingChanges
                ? new ChangeMapView(size, current.Brightness) { ShowGrid = view == View.Grid }
                : null;
            activeMap = map;
            pictureBounds = new Rectangle(PointToClient(source.Location), source.Size);
            using Bitmap buffer = new(size.Width, size.Height, PixelFormat.Format24bppRgb);
            await Task.Run(() => LiveCapture.ReadAsync(source, current, map, () => view == View.Mask,
                bytes => InvokeAsync(() => Present(buffer, bytes, stop.Token), stop.Token), stop.Token));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or
            System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException)
        {
            if (!stop.IsCancellationRequested)
            {
                live = false;
                status = error.Message;
                Console.Error.WriteLine(error);
            }
        }
        finally
        {
            picture = null;
            activeMap = null;
            session = null;
            settingsForm?.ResetRate();
            Invalidate();
            if (closing)
                Close();
            else if (live && stop.IsCancellationRequested)
                RefreshCapture();
        }
    }

    private void Present(Bitmap buffer, byte[] bytes, CancellationToken stop)
    {
        if (stop.IsCancellationRequested)
            return;

        BitmapData data = buffer.LockBits(new Rectangle(Point.Empty, buffer.Size),
            ImageLockMode.WriteOnly, buffer.PixelFormat);
        try
        {
            // FFmpeg packs rows tightly. A Windows bitmap may pad each row to four bytes.
            int rowBytes = buffer.Width * 3;
            for (int y = 0; y < buffer.Height; y++)
                Marshal.Copy(bytes, y * rowBytes, data.Scan0 + y * data.Stride, rowBytes);
        }
        finally
        {
            buffer.UnlockBits(data);
        }
        picture = buffer;
        settingsForm?.FrameReceived();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (picture != null && session is { IsCancellationRequested: false })
        {
            if (picture.Size == pictureBounds.Size)
                e.Graphics.DrawImageUnscaled(picture, pictureBounds.Location);
            else
            {
                using ImageAttributes edges = new();
                edges.SetWrapMode(WrapMode.TileFlipXY);
                e.Graphics.InterpolationMode = InterpolationMode.Bilinear;
                e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
                e.Graphics.DrawImage(picture, pictureBounds, 0, 0, picture.Width, picture.Height,
                    GraphicsUnit.Pixel, edges);
            }
        }
        else if (!dragging && session is not { IsCancellationRequested: true })
        {
            string details = view switch
            {
                View.Changes or View.Grid => "Amber rise    Cyan fall    Violet color change",
                View.Mask when !settings.AdaptiveDamping => "Damping off    S   Enable adaptive grid damping",
                View.Mask => "Black   No correction    Lighter gray   Stronger correction",
                _ => $"Brightness {settings.Brightness}%    Color {settings.Color}%    Smoothing ~{settings.NominalDelayMs()} ms"
            };
            string name = view switch
            {
                View.Grid => "Adaptive grid",
                View.Changes => "Change map",
                View.Mask => "Correction mask",
                _ => settings.AdaptiveDamping ? "Live region   /   Adaptive damping" : "Live region"
            };
            TextRenderer.DrawText(e.Graphics, $"{name}   /   {status}\n" +
                $"{details}    Target {settings.TargetFps} fps\n\n" +
                "C   Mask      M   Map      Q   Grid      S   Settings      Space   Start / stop      F11   Fullscreen      Esc   Exit\n" +
                "Experimental. Flashes can remain. Moving or closing reveals the desktop.",
                Font, ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        closing = true;
        live = false;
        if (session != null)
        {
            e.Cancel = true;
            session.Cancel();
        }
        base.OnFormClosing(e);
    }
}
