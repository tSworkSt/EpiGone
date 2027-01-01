using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

enum LiveView { Picture, Changes, Grid, Pulses, Spatial, Overlay, Together, Mask, Contours }

sealed partial class LiveMirror : Form
{
    private const uint ExcludeFromCapture = 0x11;
    private const int WsExTransparent = 0x20;
    private static readonly string LiveTitle = $"EpiGone  /  Live   {Application.ProductVersion.Split('+')[0]}   •   Space   Start / stop   •   S   Settings   •   O   Overlay";
    private const string SpatialLegend = "Cyan travel    Amber together    Violet both    Gray unclear";
    private const string MapTitle = "Change map   /   Q   Show grid     •     M   Live     •     Amber +   Cyan −   Violet color";
    private const string GridTitle = "Adaptive grid   /   Q   Hide grid     •     M   Live     •     Amber +   Cyan −   Violet color";
    private readonly string settingsPath;
    private LiveSettings settings;
    private LiveSettingsForm? settingsForm;
    private Bitmap? picture;
    private Rectangle pictureBounds;
    private string? failureNotice;
    private Rectangle windowedBounds;
    private CancellationTokenSource? session;
    private bool live, dragging, closing;
    private volatile LiveView view;
    private bool ShowingChanges => view is LiveView.Changes or LiveView.Grid;
    private bool ShowingPulses => view is LiveView.Pulses or LiveView.Spatial;
    private bool ShowingOverlay => view is LiveView.Overlay or LiveView.Together;
    private string SpatialHint => settings.LookaheadSteps == 0 ? "S   Set pulse lookahead above zero" : SpatialLegend;
    private string OverlayHint => !settings.UsesPulseCorrection()
        ? "S   Enable pulse correction and nonzero lookahead"
        : view == LiveView.Together
            ? "A   Show all   •   Amber together    Violet also traveling"
            : $"A   Together only   •   {SpatialLegend}";
    private bool Correcting => settings.UsesAdaptiveBlending() || settings.AdaptiveDamping || settings.UsesPulseCorrection();
    private ChangeMapView? activeMap;
    private string status = "Stopped   •   Position this window over the area to filter";

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            // Chromium stops painting fully covered windows. This paint-order flag
            // keeps our mirror out of its occlusion calculation. Keep the form
            // non-layered so it still paints opaquely and receives mouse input.
            parameters.ExStyle |= WsExTransparent;
            return parameters;
        }
    }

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
        LiveShortcuts.Bind(this, RunShortcut);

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

    private void RunShortcut(Keys key)
    {
        switch (key)
        {
            case Keys.Escape:
                Close();
                break;
            case Keys.S:
                RestoreInput();
                OpenSettings();
                break;
            case Keys.T:
                ToggleClickThrough();
                break;
            case Keys.C:
                SelectView(view is LiveView.Mask or LiveView.Contours ? LiveView.Picture : LiveView.Mask);
                break;
            case Keys.B:
                SelectView(view == LiveView.Contours ? LiveView.Mask : LiveView.Contours);
                break;
            case Keys.P:
                SelectView(view == LiveView.Pulses ? LiveView.Picture : LiveView.Pulses);
                break;
            case Keys.V:
                SelectView(view == LiveView.Spatial ? LiveView.Picture : LiveView.Spatial);
                break;
            case Keys.O:
                SelectView(ShowingOverlay ? LiveView.Picture : LiveView.Overlay);
                break;
            case Keys.A:
                SelectView(view == LiveView.Together ? LiveView.Overlay : LiveView.Together);
                break;
            case Keys.M:
                SelectView(ShowingChanges ? LiveView.Picture : LiveView.Changes);
                break;
            case Keys.Q:
                SelectView(view == LiveView.Grid ? LiveView.Changes : LiveView.Grid);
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

    private void SelectView(LiveView next)
    {
        RestoreInput();
        bool wasRaw = ShowingChanges;
        bool wasPulses = ShowingPulses;
        view = next;
        UpdateTitle();

        // P and V each start with an empty trace. M/Q can share their history.
        if (wasRaw != ShowingChanges || wasPulses || ShowingPulses)
        {
            RefreshCapture();
            return;
        }
        if (activeMap != null)
            activeMap.ShowGrid = view == LiveView.Grid;
        Invalidate();
    }

    private void UpdateTitle()
    {
        Text = view switch
        {
            LiveView.Changes => MapTitle,
            LiveView.Grid => GridTitle,
            LiveView.Pulses => $"Pulse map   /   P   Live   •   ~{settings.PulseMapDelayMs()} ms   •   Amber ?   Red pulse   Blue held",
            LiveView.Spatial => $"Spatial timing   /   V   Live   •   {SpatialHint}",
            LiveView.Overlay or LiveView.Together => $"Spatial overlay   /   O   Live   •   {OverlayHint}",
            LiveView.Mask or LiveView.Contours when !Correcting =>
                "Correction mask   /   Damping off     •     S   Enable adaptive blending, grid or pulses     •     C   Live",
            LiveView.Mask => "Correction mask   /   B   Show curves     •     C   Live     •     Lighter   Larger change",
            LiveView.Contours => "Bézier contours   /   B   Hide curves     •     C   Live     •     Cyan   Correction boundary",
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
        RestoreInput();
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
        failureNotice = null;
        DoubleBuffered = true;
        pictureBounds = Rectangle.Empty;
        status = view switch
        {
            LiveView.Pulses or LiveView.Spatial => "Filling the pulse buffer…",
            LiveView.Changes or LiveView.Grid => "Starting the change map…",
            _ => "Filling the frame buffer…"
        };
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
            activeMap = null;
            Func<byte[], byte[]>? diagnostic = null;
            if (ShowingChanges)
            {
                activeMap = new ChangeMapView(size, current.Brightness) { ShowGrid = view == LiveView.Grid };
                diagnostic = activeMap.Render;
            }
            else if (ShowingPulses)
                diagnostic = new PulseMapView(size, current, spatial: view == LiveView.Spatial).Render;
            pictureBounds = new Rectangle(PointToClient(source.Location), source.Size);
            using Bitmap buffer = new(size.Width, size.Height, PixelFormat.Format24bppRgb);
            await Task.Run(() => LiveCapture.ReadAsync(source, current, diagnostic, () => view,
                bytes => InvokeAsync(() => Present(buffer, bytes, stop.Token), stop.Token), stop.Token));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException ||
            IsDisplayError(error))
        {
            if (!stop.IsCancellationRequested)
            {
                StopAfterFailure("Capture", error);
                Console.Error.WriteLine(error);
            }
        }
        finally
        {
            RestoreInput();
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
            if (data.Stride == rowBytes)
                Marshal.Copy(bytes, 0, data.Scan0, rowBytes * buffer.Height);
            else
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
        // Avoid retrying the failed image or status-strip draw on every repaint.
        if (failureNotice != null)
        {
            e.Graphics.Clear(Color.Black);
            TextRenderer.DrawText(e.Graphics, failureNotice, Font, ClientRectangle, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }

        try
        {
            base.OnPaint(e);
            PaintMirror(e);
        }
        catch (Exception error) when (session != null && IsDisplayError(error))
        {
            // Handle the fault inside OnPaint so WinForms can keep repainting this control.
            StopAfterFailure("Paint", error);
            e.Graphics.Clear(Color.Black);
        }
    }

    private void PaintMirror(PaintEventArgs e)
    {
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
                LiveView.Changes or LiveView.Grid => "Amber rise    Cyan fall    Violet color change",
                LiveView.Pulses => $"Amber incomplete    Red pulse    Blue sustained    Lookahead ~{settings.PulseMapDelayMs()} ms",
                LiveView.Spatial => SpatialHint,
                LiveView.Overlay or LiveView.Together => OverlayHint,
                LiveView.Mask or LiveView.Contours when !Correcting => "Damping off    S   Enable adaptive blending, grid or pulses",
                LiveView.Mask => "Black   No correction    Lighter gray   Larger change",
                LiveView.Contours => "Cyan   Correction boundary    B   Hide curves    C   Live",
                _ => $"Brightness {settings.Brightness}%    Color {settings.Color}%    Picture delay ~{settings.NominalDelayMs()} ms"
            };
            string name = view switch
            {
                LiveView.Grid => "Adaptive grid",
                LiveView.Pulses => "Pulse map",
                LiveView.Spatial => "Spatial timing",
                LiveView.Overlay or LiveView.Together => "Spatial overlay",
                LiveView.Changes => "Change map",
                LiveView.Mask => "Correction mask",
                LiveView.Contours => "Bézier contours",
                _ => settings.UsesAdaptiveBlending() ? "Live region   /   Adaptive blending" :
                    settings.UsesPulseCorrection() ? "Live region   /   Pulse correction" :
                    settings.AdaptiveDamping ? "Live region   /   Adaptive damping" : "Live region"
            };
            TextRenderer.DrawText(e.Graphics, $"{name}   /   {status}\n" +
                $"{details}    Target {settings.TargetFps} fps\n\n" +
                "Space   Start / stop    S   Settings    T   Click-through    F11   Fullscreen    Esc   Exit\n" +
                "O   Optional overlay    V   Spatial map    C   Correction mask\n" +
                "Experimental. Flashes can remain. Moving or closing reveals the desktop.",
                Font, ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
        DrawInputStatus(e.Graphics);
        if (ShowingOverlay && picture != null)
            DrawOverlayStatus(e.Graphics);
    }

    // Keep the indicator next to the input strip even between events.
    private void DrawOverlayStatus(Graphics graphics)
    {
        string label = !settings.UsesPulseCorrection() ? OverlayHint :
            view == LiveView.Together ? "Together only   ·   A   All   ·   O   Off" :
            "Overlay on   ·   O   Off   ·   A   Together only";
        int level = Math.Min(56, settings.Brightness * 255 / 100);
        int pad = LogicalToDeviceUnits(4);
        int bottom = ClientSize.Height - LogicalToDeviceUnits(34);
        Rectangle box = new(pad, bottom - Font.Height, ClientSize.Width - 2 * pad, Font.Height);
        TextRenderer.DrawText(graphics, label, Font, box, Color.FromArgb(level, level, level), Color.Black,
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        RestoreInput();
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
