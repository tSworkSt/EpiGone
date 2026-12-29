using System.Runtime.InteropServices;

sealed partial class LiveMirror
{
    private const int ExtendedStyle = -20, Layered = 0x80000;
    private const int HotKeyMessage = 0x0312, RestoreId = 0x4550;
    private const uint ControlShiftNoRepeat = 0x0002 | 0x0004 | 0x4000;
    private bool clickThrough, restoreRegistered;
    private string? inputError;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowStyle(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowStyle(nint window, int index, int style);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);

    private void ToggleClickThrough()
    {
        if (clickThrough)
        {
            RestoreInput();
            return;
        }
        if (picture == null || view != LiveView.Picture || session is not { IsCancellationRequested: false })
            return;

        // A busy or restricted global shortcut leaves Alt+Tab and the local T key available.
        restoreRegistered = RegisterHotKey(Handle, RestoreId, ControlShiftNoRepeat, (uint)Keys.F8);
        inputError = null;
        clickThrough = true;
        int style = GetWindowStyle(Handle, ExtendedStyle);
        // Layered + WS_EX_TRANSPARENT passes clicks across process boundaries.
        // Alpha stays fully opaque. Never show an unfiltered copy underneath.
        if (style == 0 || SetWindowStyle(Handle, ExtendedStyle, style | Layered) == 0 ||
            !SetLayeredWindowAttributes(Handle, 0, 255, 2 /* LWA_ALPHA */) ||
            !SetWindowDisplayAffinity(Handle, ExcludeFromCapture))
        {
            RestoreInput();
            inputError = "T · Retry";
        }
        Invalidate();
    }

    private void RestoreInput()
    {
        inputError = null;
        if (!clickThrough)
            return;
        clickThrough = false;
        int style = GetWindowStyle(Handle, ExtendedStyle);
        bool restored = style != 0 && SetWindowStyle(Handle, ExtendedStyle, style & ~Layered) != 0;
        ReleaseShortcut();
        if (!restored)
            RecreateHandle();

        if (!SetWindowDisplayAffinity(Handle, ExcludeFromCapture))
        {
            live = false;
            status = "Capture stopped. Windows could not exclude the mirror.";
            session?.Cancel();
        }
        Invalidate();
    }

    private void ReleaseShortcut()
    {
        if (restoreRegistered)
            UnregisterHotKey(Handle, RestoreId);
        restoreRegistered = false;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == HotKeyMessage && message.WParam == RestoreId && clickThrough)
        {
            RestoreInput();
            Activate();
            return;
        }
        try
        {
            base.WndProc(ref message);
        }
        catch (Exception error) when (session != null && failureNotice == null)
        {
            // WinForms can fail while allocating its paint buffer before OnPaint runs.
            const int wmPaint = 0x000F;
            if (message.Msg == wmPaint && IsDisplayError(error))
            {
                DoubleBuffered = false;
                StopAfterFailure("Paint buffer", error);
                return;
            }
            LogFailure($"Window message 0x{message.Msg:X4}", error);
            throw;
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        ReleaseShortcut();
        clickThrough = false;
        base.OnHandleDestroyed(e);
    }

    private void DrawInputStatus(Graphics graphics)
    {
        string help = inputError ?? (picture != null && view == LiveView.Picture ? "T" : "T when live");
        if (clickThrough)
            help = restoreRegistered ? "Ctrl+Shift+F8" : "Alt+Tab → T";
        string text = $"Click-through {(clickThrough ? "ON" : "OFF")}  ·  {help}";
        int pad = LogicalToDeviceUnits(4);
        int width = Math.Max(1, ClientSize.Width - 4 * pad);
        // Keep a single strip even in a small, high-DPI picture-in-picture window.
        float height = Math.Clamp(width / 17f, 8, LogicalToDeviceUnits(13));
        using Font font = new("Segoe UI", height, GraphicsUnit.Pixel);
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        Size label = TextRenderer.MeasureText(graphics, text, font, new Size(width, int.MaxValue), flags);
        Rectangle box = new(pad, ClientSize.Height - label.Height - 3 * pad,
            Math.Min(width, label.Width) + 2 * pad, label.Height + 2 * pad);
        graphics.FillRectangle(Brushes.Black, box);
        box.Inflate(-pad, -pad);
        Color ink = clickThrough ? Color.FromArgb(117, 194, 176) : Color.FromArgb(133, 153, 165);
        TextRenderer.DrawText(graphics, text, font, box, ink, flags);
    }
}
