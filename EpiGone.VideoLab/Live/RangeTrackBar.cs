using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

// Keep native keyboard, mouse and accessibility behavior. Only paint the track and thumb.
sealed class RangeTrackBar : TrackBar
{
    private const int GetThumbRect = 0x0400 + 25, GetChannelRect = 0x0400 + 26;
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint handle, int message, nint parameter, out NativeRect rect);

    private int from, to;
    private Color marker;

    public RangeTrackBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public void MarkRange(int start, int end, Color color)
    {
        from = start;
        to = end;
        marker = color;
        Invalidate();
    }

    protected override void OnValueChanged(EventArgs e)
    {
        base.OnValueChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        SendMessage(Handle, GetChannelRect, 0, out NativeRect track);
        SendMessage(Handle, GetThumbRect, 0, out NativeRect thumb);
        // The channel includes half a thumb at each end, even after DPI scaling.
        float radius = (thumb.Right - thumb.Left) / 2f;
        float left = track.Left + radius, right = track.Right - radius;
        float x = thumb.Left + radius, y = (thumb.Top + thumb.Bottom) / 2f;
        float Position(int value) => left + (right - left) * (value - Minimum) / (Maximum - Minimum);
        float scale = DeviceDpi / 96f;
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using Pen line = new(Enabled ? Color.FromArgb(86, 116, 131) : Color.FromArgb(53, 62, 70), 5 * scale)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(line, left, y, right, y);
        if (Enabled)
        {
            line.Color = Color.FromArgb(103, 199, 186);
            g.DrawLine(line, left, y, x, y);
            if (from < to)
            {
                line.Color = marker;
                g.DrawLine(line, Position(from), y, Position(to), y);
            }
        }

        using SolidBrush knob = new(Enabled ? Color.FromArgb(230, 242, 245) : Color.FromArgb(81, 93, 103));
        g.FillEllipse(knob, x - radius, y - radius, 2 * radius, 2 * radius);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, ClientRectangle, knob.Color, BackColor);
    }
}
