#!/usr/bin/env dotnet
#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property OutputType=Exe
#:property DisableWinExeOutputInference=true
#:property PublishAot=false
#:include ../EpiGone.VideoLab/FFmpeg.cs
#:include ../EpiGone.VideoLab/Brightness.cs
#:include ../EpiGone.VideoLab/RegionColor.cs
#:include ../EpiGone.VideoLab/ChangeMap.cs
#:include ../EpiGone.VideoLab/PulseMap.cs
#:include ../EpiGone.VideoLab/CorrectionMask.cs
#:include ../EpiGone.VideoLab/AdaptiveGrid.cs
#:include ../EpiGone.VideoLab/Live/AdaptiveBlend.cs
#:include ../EpiGone.VideoLab/Live/ScrollTracker.cs
#:include ../EpiGone.VideoLab/Live/AdaptiveDamping.cs
#:include ../EpiGone.VideoLab/Live/DampingFeather.cs
#:include ../EpiGone.VideoLab/Live/ContourFeather.cs
#:include ../EpiGone.VideoLab/Live/ChangeMapView.cs
#:include ../EpiGone.VideoLab/Live/PulseMapView.cs
#:include ../EpiGone.VideoLab/Live/PulseTiming.cs
#:include ../EpiGone.VideoLab/Live/PulseOverlay.cs
#:include ../EpiGone.VideoLab/Live/PulseCorrection.cs
#:include ../EpiGone.VideoLab/Live/PulseMotion.cs
#:include ../EpiGone.VideoLab/Live/CorrectionMaskView.cs
#:include ../EpiGone.VideoLab/Live/MaskContours.cs
#:include ../EpiGone.VideoLab/Live/FrameWindow.cs
#:include ../EpiGone.VideoLab/Live/LiveCapture.cs
#:include ../EpiGone.VideoLab/Live/LiveMirror.cs
#:include ../EpiGone.VideoLab/Live/LiveMirror.ClickThrough.cs
#:include ../EpiGone.VideoLab/Live/LiveMirror.Failures.cs
#:include ../EpiGone.VideoLab/Live/LiveShortcuts.cs
#:include ../EpiGone.VideoLab/Live/LiveSettings.cs
#:include ../EpiGone.VideoLab/Live/LiveSettingsForm.cs
#:include ../EpiGone.VideoLab/Live/RangeTrackBar.cs
using System.Diagnostics;
using System.Runtime.InteropServices;

// Opt-in Windows integration check. Cover a small test patch with the real live mirror.
static class LiveChecks
{
    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint handle, uint message, nint key, nint data);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint handle, int index);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll")]
    private static extern bool GetWindowDisplayAffinity(nint window, out uint affinity);

    [STAThread]
    static void Main()
    {
        CheckChanges();
        CheckPulses();
        CheckPulseTiming();
        CheckPulseOverlay();
        CheckPulseCorrection();
        CheckPulsePixels();
        CheckPulseMotion();
        CheckLocalRecovery();
        CheckAdaptiveBlend();
        CheckFrameWindow();
        CheckScrolling();
        CheckGrid();
        CheckPeakDifference();
        CheckDamping();
        CheckFeather();
        CheckBezierFeather();
        CheckContours();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        string shaders = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "Live")).FullName;
        File.Copy("EpiGone.VideoLab/Live/Dampen.glsl", Path.Combine(shaders, "Dampen.glsl"), true);
        CheckLiveTiming();
        using Form target = new()
        {
            StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None,
            Bounds = new Rectangle(48, 48, 910, 344), BackColor = Color.FromArgb(96, 96, 96),
            TopMost = true, ShowInTaskbar = false
        };
        // Fixed boundaries at desktop x=416 and y=288 make border/offset errors visible.
        target.Paint += (_, e) =>
        {
            e.Graphics.FillRectangle(Brushes.Gray, 368, 0, 542, 344);
            using SolidBrush red = new(Color.FromArgb(96, 32, 32));
            e.Graphics.FillRectangle(red, 460, 88, 72, 48);
            e.Graphics.FillRectangle(Brushes.Black, 0, 240, 910, 104);
        };
        // Never read or overwrite the user's own settings during a test.
        string settingsPath = Path.Combine(Path.GetTempPath(), $"epigone-live-{Guid.NewGuid():N}.json");
        string failurePath = Path.ChangeExtension(settingsPath, "failure.log");
        LiveSettings expectedDefaults = new()
        {
            Brightness = 50, Color = 40, TargetFps = 24, MaxEdge = 1920,
            SmoothingSteps = 1, LookaheadSteps = 7, AdaptiveBlending = true,
            FollowScrolling = true, PulseCorrection = true, AdaptiveDamping = true,
            TransitionMs = 150, FeatherPixels = 2, BezierFeather = true
        };
        LiveSettings fresh = LiveSettings.Load(settingsPath);
        if (fresh != expectedDefaults || fresh.SmoothingFrames() != 1 || fresh.LookaheadFrames() != 7 ||
            fresh.NominalDelayMs() != 292 || fresh.ProcessingSize(new Size(1600, 2560)) != new Size(1200, 1920))
            throw new InvalidDataException("A fresh profile did not load the 24 fps live preset.");

        // The alignment and disabled-filter checks below use the original 22% profile.
        // Load it as legacy JSON, then remove the fixture to detect unexpected writes.
        File.WriteAllText(settingsPath, "{}");
        using LiveMirror mirror = new(settingsPath) { StartPosition = FormStartPosition.Manual, Location = new Point(80, 72) };
        File.Delete(settingsPath);
        using Bitmap sample = new(960, 400);
        void Key(Keys key)
        {
            if (Control.ModifierKeys != Keys.None)
                Console.Error.WriteLine($"Test shortcut {key} received with modifiers {Control.ModifierKeys}.");
            SendMessage(mirror.Handle, 0x0100 /* WM_KEYDOWN */, (int)key, 0);
            SendMessage(mirror.Handle, 0x0101 /* WM_KEYUP */, (int)key, 0);
        }
        void ReadWindow() => mirror.DrawToBitmap(sample, new Rectangle(Point.Empty, mirror.Size));
        int Level(int screenX, int screenY) => sample.GetPixel(screenX - mirror.Left, screenY - mirror.Top).R;

        void CheckMirrorStyle()
        {
            const int extendedStyle = -20, transparent = 0x20, layered = 0x80000;
            int style = GetWindowLong(mirror.Handle, extendedStyle);
            Point center = mirror.PointToScreen(new Point(mirror.ClientSize.Width / 2, mirror.ClientSize.Height / 2));
            nint hit = WindowFromPoint(center);
            if ((style & (transparent | layered)) != transparent || mirror.Opacity != 1 || hit != mirror.Handle)
                throw new InvalidDataException("The mirror must avoid Chromium occlusion while staying opaque and interactive. " +
                    $"Style={style:X}, opacity={mirror.Opacity}, hit={hit}, mirror={mirror.Handle}, modifiers={Control.ModifierKeys}.");
        }

        mirror.Shown += async (_, _) =>
        {
            try
            {
                // Simulate releases delivered when a system overlay returns focus.
                SendMessage(mirror.Handle, 0x0101, (int)Keys.S, 0);
                SendMessage(mirror.Handle, 0x0101, (int)Keys.Escape, 0);
                if (mirror.IsDisposed || mirror.OwnedForms.Length != 0)
                    throw new InvalidDataException("A stray key release opened settings or closed the mirror.");
                mirror.ClientSize = new Size(285, 151);
                await Task.Delay(200);
                Key(Keys.T);
                CheckMirrorStyle();
                Key(Keys.Space);
                await WaitFor(() => Level(160, 150) is >= 19 and <= 23, "first muted frame");
                Rectangle client = mirror.RectangleToScreen(mirror.ClientRectangle);
                foreach (int x in new[] { client.Left, client.Right - 1 })
                foreach (int y in new[] { client.Top, client.Bottom - 1 })
                    if (Level(x, y) is < 19 or > 23)
                        throw new InvalidDataException("A native frame should fill the whole client area.");

                // Force the focus-based fallback. Restricted desktops already deny registration.
                bool reserved = RegisterHotKey(target.Handle, 1, 0x6, (uint)Keys.F8);
                try
                {
                    Key(Keys.T);
                    if (WindowFromPoint(new Point(160, 150)) != target.Handle)
                        throw new InvalidDataException("The underlying window did not receive hit tests.");
                    target.Activate();
                    mirror.Activate();
                    Key(Keys.T);
                    CheckMirrorStyle();
                }
                finally
                {
                    if (reserved)
                        UnregisterHotKey(target.Handle, 1);
                }
                Key(Keys.T);
                if (WindowFromPoint(new Point(160, 150)) != target.Handle ||
                    !GetWindowDisplayAffinity(mirror.Handle, out uint affinity) || affinity != 0x11)
                    throw new InvalidDataException("Click-through lost the underlying target or capture exclusion.");

                // A gentle darkening should cross intermediate levels rather than jump to the end.
                target.BackColor = Color.FromArgb(48, 48, 48);
                await WaitFor(() => Level(160, 150) is >= 14 and <= 18, "intermediate gray");
                await WaitFor(() => Level(160, 150) is >= 9 and <= 12, "settled gray");

                SendMessage(mirror.Handle, 0x0312 /* WM_HOTKEY */, 0x4550, 0);
                CheckMirrorStyle();
                // Simulate a drawing fault while clicks are going to the covered window.
                Key(Keys.T);
                void FailPaint(object? sender, PaintEventArgs e) =>
                    throw new ArgumentException("Simulated live drawing failure");
                mirror.Paint += FailPaint;
                mirror.Refresh();
                mirror.Paint -= FailPaint;
                CheckMirrorStyle();
                string log = File.ReadAllText(failurePath);
                if (!log.Contains("ClickThrough=True") || !log.Contains("Simulated live drawing failure") ||
                    !log.Contains("FailPaint"))
                    throw new InvalidDataException("The paint diagnostic lost the original state or stack trace.");
                ReadWindow();
                if (Level(client.Left + 1, client.Top + 1) != 0)
                    throw new InvalidDataException("The mirror retained a picture after the drawing error.");
                Key(Keys.Space);
                await WaitFor(() => Level(160, 150) is >= 9 and <= 12, "first filtered frame after recovery");
                Key(Keys.T);
                mirror.Location = new Point(212, 80);
                await WaitForBoundary();
                CheckMirrorStyle();
                mirror.ClientSize = new Size(669, 241);
                await WaitForBoundary();
                CheckMirrorStyle();
                if (Level(864, 287) < 26 || Level(864, 288) > 1)
                    throw new InvalidDataException("Resizing changed the row alignment or stretched the old region.");

                mirror.WindowState = FormWindowState.Minimized;
                await Task.Delay(350);
                target.BackColor = Color.FromArgb(96, 96, 96);
                mirror.WindowState = FormWindowState.Normal;
                await WaitFor(() => Level(415, 150) is >= 19 and <= 23 &&
                    Level(416, 150) is >= 26 and <= 30, "new pixels after restoring the window");

                Key(Keys.Space);
                target.BackColor = Color.FromArgb(48, 48, 48);
                await Task.Delay(350);
                Rectangle previous = mirror.Bounds;
                mirror.WindowState = FormWindowState.Maximized;
                CheckMirrorStyle();
                mirror.WindowState = FormWindowState.Normal;
                Key(Keys.F11);
                CheckMirrorStyle();
                if (mirror.FormBorderStyle != FormBorderStyle.None || !mirror.TopMost)
                    throw new InvalidDataException("Expected a topmost fullscreen window.");
                Key(Keys.F11);
                CheckMirrorStyle();
                if (mirror.Bounds != previous || mirror.FormBorderStyle != FormBorderStyle.Sizable)
                    throw new InvalidDataException("Fullscreen did not restore the selected rectangle.");
                Key(Keys.Space);
                await WaitForBoundary();
                Color before = sample.GetPixel(544 - mirror.Left, 160 - mirror.Top);
                if (before.R <= before.B)
                    throw new InvalidDataException("Expected a muted tint in the legacy profile.");

                Key(Keys.C);
                await WaitFor(() => mirror.Text.Contains("Damping off") && Level(360, 150) == 0 &&
                    Level(500, 150) == 0, "black correction mask with damping disabled");
                Key(Keys.C);
                await WaitForBoundary();

                Key(Keys.S);
                LiveSettingsForm panel = mirror.OwnedForms.OfType<LiveSettingsForm>().Single();
                TrackBar Slider(string name) => (TrackBar)panel.Controls[name]!;
                TrackBar color = Slider("Color");
                Slider("Brightness").Value = 40;
                if (color.Value != 6 || color.Minimum != 0 || color.Maximum != 100)
                    throw new InvalidDataException("Raising brightness changed the color value or slider scale.");
                Slider("Brightness").Value = 4;
                if (color.Value != 4 || color.Maximum != 100)
                    throw new InvalidDataException("Color should not exceed the brightness gain.");
                color.Value = 50;
                if (color.Value != 4)
                    throw new InvalidDataException("Dragging color above brightness should clamp the value.");
                Slider("Brightness").Value = 40;
                if (color.Value != 4 || color.Maximum != 100)
                    throw new InvalidDataException("Raising brightness should leave the capped color in place.");
                color.Value = 0;
                TrackBar history = Slider("Smoothing radius");
                TrackBar lookahead = Slider("Pulse lookahead");
                CheckBox blending = (CheckBox)panel.Controls["AdaptiveBlending"]!;
                CheckBox scrolling = (CheckBox)panel.Controls["FollowScrolling"]!;
                TrackBar transition = Slider("Grid transition");
                if (transition.Enabled || transition.Value != 20)
                    throw new InvalidDataException("Grid transitions start at one second and require grid damping.");
                if (scrolling.Checked || scrolling.Enabled)
                    throw new InvalidDataException("Scroll tracking must start off and require adaptive blending.");
                if (blending.Checked || !blending.Enabled)
                    throw new InvalidDataException("Legacy profiles must keep adaptive blending off.");
                CheckBox pulses = (CheckBox)panel.Controls["PulseCorrection"]!;
                if (pulses.Checked || !pulses.Enabled)
                    throw new InvalidDataException("Legacy profiles must keep pulse correction off.");
                Label hint = (Label)panel.Controls["LookaheadHint"]!;
                lookahead.Value = 6; // 240 ms
                if (!hint.Text.Contains("Short lookahead") || !hint.Text.Contains("280 ms") || history.Value != FFmpeg.StrictRadius)
                    throw new InvalidDataException("A short lookahead should warn without changing history.");
                lookahead.Value = 7; // 280 ms
                if (hint.Text.Contains("Short lookahead") || !hint.Text.Contains("280 ms"))
                    throw new InvalidDataException("The warning should clear at the recommended duration.");
                history.Value = 0;
                if (lookahead.Value != LiveSettings.RecommendedLookaheadSteps)
                    throw new InvalidDataException("Changing history also changed the lookahead.");
                lookahead.Value = 0;
                if (blending.Enabled)
                    throw new InvalidDataException("With both windows off there is no blend to adjust.");
                if (pulses.Enabled)
                    throw new InvalidDataException("Without lookahead no pulse can be confirmed.");
                Slider("Target FPS").Value = 15;
                Slider("Processing resolution").Value = 0; // 320 px on the longer side
                CheckBox adaptive = (CheckBox)panel.Controls["AdaptiveDamping"]!;
                if (adaptive.Checked)
                    throw new InvalidDataException("Adaptive damping should start off.");
                TrackBar feather = Slider("Feather width");
                CheckBox bezier = (CheckBox)panel.Controls["BezierFeather"]!;
                if (feather.Enabled || feather.Value != 0 || bezier.Enabled || bezier.Checked)
                    throw new InvalidDataException("Feathering should start off and require adaptive damping.");
                adaptive.Checked = true;
                if (!feather.Enabled || bezier.Enabled)
                    throw new InvalidDataException("Bézier feathering also requires a nonzero width.");
                feather.Value = 4;
                if (!bezier.Enabled)
                    throw new InvalidDataException("The selected width should enable Bézier feathering.");
                bezier.Checked = true;
                Slider("Brightness").Value = 4;
                if (feather.Enabled || bezier.Enabled)
                    throw new InvalidDataException("One-level steps cannot be feathered.");
                Slider("Brightness").Value = 40;
                if (!feather.Enabled || feather.Value != 4 || !bezier.Enabled || !bezier.Checked)
                    throw new InvalidDataException("Changing brightness lost the selected feather settings.");
                if (File.Exists(settingsPath))
                    throw new InvalidDataException("Dragging should not apply or save settings.");
                ((Button)panel.Controls["Apply and save"]!).PerformClick();
                await WaitFor(() => Level(410, 150) is >= 18 and <= 21 &&
                    Level(422, 150) is >= 49 and <= 53, "aligned scaled output at the new brightness");
                Color after = sample.GetPixel(544 - mirror.Left, 160 - mirror.Top);
                if (Math.Abs(after.R - after.B) > 1 || Level(864, 280) < 49 || Level(864, 298) > 1)
                    throw new InvalidDataException("The processing limit changed coverage or color was not removed.");
                LiveSettings saved = LiveSettings.Load(settingsPath);
                if (!hint.Text.Contains("Short lookahead"))
                    throw new InvalidDataException("Saving a short lookahead should keep its warning visible.");
                if (saved != new LiveSettings { Brightness = 40, Color = 0, SmoothingSteps = 0, LookaheadSteps = 0,
                    MaxEdge = 320, TargetFps = 15, AdaptiveDamping = true, FeatherPixels = 4, BezierFeather = true } ||
                    saved.ProcessingSize(new Size(2560, 1600)) != new Size(320, 200))
                    throw new InvalidDataException("Settings did not persist.");
                // Frame blending is off. Only grid damping can produce intermediate values here.
                target.BackColor = Color.FromArgb(128, 128, 128);
                await WaitFor(() => Level(360, 150) is >= 24 and <= 46 &&
                    Level(500, 150) is >= 49 and <= 53, "an adaptive step with a quiet neighbor");
                await WaitFor(() => Level(360, 150) is >= 49 and <= 53, "adaptive rise settling");
                target.BackColor = Color.FromArgb(48, 48, 48);
                await WaitFor(() => Level(360, 150) is >= 18 and <= 21, "adaptive fall settling");
                await WaitFor(() => panel.Controls.OfType<Label>().Any(label => label.Text.EndsWith("fps received")),
                    "measured frame rate");
                Console.WriteLine(panel.Controls.OfType<Label>().Single(label => label.Text.EndsWith("fps received")).Text);
                Key(Keys.C);
                await WaitFor(() => Level(360, 150) == 0 && Level(500, 150) == 0 &&
                    panel.Controls.OfType<Label>().Any(label => label.Text.EndsWith("fps received")),
                    "quiet mask without restarting the live buffer");
                Key(Keys.B);
                bool HasContour()
                {
                    // The corrected area ends near x=416, allowing for cell size and scaling.
                    for (int x = 396; x <= 436; x++)
                    {
                        Color pixel = sample.GetPixel(x - mirror.Left, 150 - mirror.Top);
                        if (pixel.G > pixel.R + 3 && pixel.B > pixel.R + 3)
                            return true;
                    }
                    return false;
                }
                target.BackColor = Color.FromArgb(128, 128, 128);
                await WaitFor(() => Level(360, 150) is > 0 and <= 56 && Level(500, 150) == 0 && HasContour(),
                    "a correction on the changing left side with a cyan contour");
                await WaitFor(() => Level(360, 150) == 0 && !HasContour(), "mask and contours clearing together");
                Key(Keys.B);
                if (!mirror.Text.StartsWith("Correction mask"))
                    throw new InvalidDataException("B should return to the plain mask.");
                Key(Keys.B);
                Key(Keys.C);
                await WaitFor(() => Level(360, 150) is >= 49 and <= 53 &&
                    panel.Controls.OfType<Label>().Any(label => label.Text.EndsWith("fps received")),
                    "filtered picture advancing behind the mask");
                target.BackColor = Color.FromArgb(48, 48, 48);
                await WaitFor(() => Level(360, 150) is >= 18 and <= 21, "restored input before map checks");
                Key(Keys.M);
                await WaitFor(() => panel.Controls.OfType<Label>().Any(label => label.Text == "No frames yet"),
                    "fresh capture on entering the change map");
                await WaitFor(() => Level(410, 150) == 0 && Level(422, 150) == 0 &&
                    panel.Controls.OfType<Label>().Any(label => label.Text.EndsWith("fps received")),
                    "quiet change map on a static desktop");
                target.BackColor = Color.FromArgb(96, 96, 96);
                await WaitFor(() => Level(360, 150) > 4 && Level(500, 150) == 0,
                    "localized change on the left only");
                await WaitFor(() => Level(360, 150) == 0, "change trace fading away");
                Rectangle mapArea = mirror.RectangleToScreen(mirror.ClientRectangle);
                // The first 64-sample boundary is one fifth of the 320-sample map.
                int lineX = mapArea.Left + mapArea.Width / 5;
                int lineY = mapArea.Top + mapArea.Height / 3;
                Key(Keys.Q);
                await WaitFor(() => Level(lineX, lineY) > 1, "adaptive grid on the map");
                Key(Keys.Q);
                await WaitFor(() => Level(lineX, lineY) == 0, "plain map after hiding the grid");
                Key(Keys.M);
                await WaitFor(() => Level(360, 150) is >= 36 and <= 40 &&
                    Level(500, 150) is >= 49 and <= 53, "filtered view restored");

                // This profile has zero lookahead. A rise can only be an amber candidate.
                target.BackColor = Color.FromArgb(48, 48, 48);
                Key(Keys.P);
                await WaitFor(() => mirror.Text.StartsWith("Pulse map") && Level(360, 150) == 0 &&
                    Level(500, 150) == 0 && panel.Controls.OfType<Label>().Any(label => label.Text.EndsWith("fps received")),
                    "quiet pulse map on a fresh capture");
                target.BackColor = Color.FromArgb(128, 128, 128);
                await WaitFor(() =>
                {
                    Color mark = sample.GetPixel(360 - mirror.Left, 150 - mirror.Top);
                    return mark.R is > 0 and <= 56 && mark.R > mark.G && mark.G > 0 && mark.B == 0 && Level(500, 150) == 0;
                }, "localized amber rise with no future frames");
                await WaitFor(() => Level(360, 150) == 0, "pulse trace fading");
                Key(Keys.V);
                if (!mirror.Text.StartsWith("Spatial timing") || !mirror.Text.Contains("above zero"))
                    throw new InvalidDataException("A disabled window needs a visible lookahead hint.");
                Key(Keys.P);
                if (!mirror.Text.StartsWith("Pulse map"))
                    throw new InvalidDataException("P should switch from spatial timing to the original map.");
                Key(Keys.P);
                await WaitFor(() => Level(360, 150) is >= 49 and <= 53, "live picture after the pulse map");
                Key(Keys.O);
                if (!mirror.Text.Contains("Enable pulse correction"))
                    throw new InvalidDataException($"Missing pulse detection hint. Title={mirror.Text}, modifiers={Control.ModifierKeys}.");
                Key(Keys.O);
                lookahead.Value = 3;
                if (!pulses.Enabled)
                    throw new InvalidDataException("A short, nonzero window can still confirm brief pulses.");
                pulses.Checked = true;
                ((Button)panel.Controls["Apply and save"]!).PerformClick();
                target.BackColor = Color.FromArgb(48, 48, 48);
                await WaitFor(() => Level(360, 150) is >= 18 and <= 21 && Level(500, 150) is >= 49 and <= 53,
                    "paired capture showing only the scaled, filtered half");
                Key(Keys.V);
                await WaitFor(() => mirror.Text.StartsWith("Spatial timing") && mirror.Text.Contains("Cyan travel") &&
                    Level(360, 150) == 0 && Level(500, 150) == 0 &&
                    panel.Controls.OfType<Label>().Any(label => label.Text.EndsWith("fps received")),
                    "quiet spatial view with its own capture");
                Key(Keys.V);
                await WaitFor(() => Level(360, 150) is >= 18 and <= 21 && Level(500, 150) is >= 49 and <= 53,
                    "filtered picture restored after spatial timing");
                Label timing = (Label)panel.Controls["TimingFeedback"]!;
                if (blending.Enabled || !timing.Text.Contains("1 frame (no blend)"))
                    throw new InvalidDataException("Lookahead alone should leave the picture unblended.");
                history.Value = 2;
                if (!blending.Enabled || !transition.Enabled || !timing.Text.Contains("3 blended frames"))
                    throw new InvalidDataException("Smoothing should enable detail and report the full blend width.");
                blending.Checked = true;
                if (!scrolling.Enabled)
                    throw new InvalidDataException("Scroll tracking needs an active frame blend.");
                scrolling.Checked = true;
                transition.Value = 5;
                ((Button)panel.Controls["Apply and save"]!).PerformClick();
                await WaitFor(() => Level(360, 150) is >= 18 and <= 21 && Level(500, 150) is >= 49 and <= 53 &&
                    panel.Controls.OfType<Label>().Any(label => label.Text.EndsWith("fps received")),
                    "adaptive blending with a delayed center and independent pulse sample");
                Key(Keys.O);
                if (!mirror.Text.StartsWith("Spatial overlay") || !mirror.Text.Contains("Together only"))
                    throw new InvalidDataException("Missing the spatial overlay shortcut.");
                Key(Keys.A);
                await WaitFor(() => mirror.Text.Contains("Show all") && Level(360, 150) is >= 18 and <= 21 &&
                    Level(500, 150) is >= 49 and <= 53, "synchronized events over the quiet filtered picture");
                Key(Keys.A);
                if (!mirror.Text.Contains("Together only"))
                    throw new InvalidDataException("A should restore all timing marks.");
                Key(Keys.O);
                if (!mirror.Text.StartsWith("EpiGone") ||
                    !panel.Controls.OfType<Label>().Any(label => label.Text.EndsWith("fps received")))
                    throw new InvalidDataException("The overlay interrupted the live capture.");
                panel.Close();
                Console.WriteLine("Live region checks passed. Closing while capturing.");
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                Environment.ExitCode = 1;
            }
            finally
            {
                // A failed input check can leave shortcuts unavailable.
                if (Environment.ExitCode != 0)
                    mirror.Close();
                else
                    Key(Keys.Escape);
            }
        };
        try
        {
            File.WriteAllText(settingsPath, "{\"Radius\":9}");
            LiveSettings legacy = LiveSettings.Load(settingsPath);
            if (legacy.FeatherPixels != 0 || legacy.BezierFeather || legacy.PulseCorrection || legacy.AdaptiveBlending)
                throw new InvalidDataException("Older settings should preserve the original tile boundaries.");
            if (legacy.TargetFps != 25 || legacy.SmoothingFrames() != 9 || legacy.LookaheadFrames() != 9 ||
                (legacy with { TargetFps = 50 }).SmoothingFrames() != 18 ||
                (legacy with { TargetFps = 10, SmoothingSteps = 1 }).SmoothingFrames() != 1 ||
                (legacy with { TargetFps = 60, LookaheadSteps = 1 }).PulseMapDelayMs() != 33)
                throw new InvalidDataException("Legacy profiles and FPS changes must preserve both timing settings.");
            LiveSettings noDetection = legacy with { LookaheadSteps = 0 };
            noDetection.Save(settingsPath);
            if (LiveSettings.Load(settingsPath) != noDetection || noDetection.PulseMapDelayMs() != 0 || noDetection.NominalDelayMs() != 360)
                throw new InvalidDataException("An explicit zero lookahead must survive a nonzero saved history.");
            if (FFmpeg.CenteredBlend(0) != "" ||
                FFmpeg.CenteredBlend(9) != "tmix=frames=10,tmix=frames=10,trim=start_frame=9" ||
                FFmpeg.CenteredBlend(9, trimStart: false) != "tmix=frames=10,tmix=frames=10")
                throw new InvalidDataException("Off and centered blends must preserve the previous capture path.");
            File.Delete(settingsPath);
            target.Show();
            Application.Run(mirror);
            if (Environment.ExitCode != 0)
                return;
            using LiveMirror reopened = new(settingsPath) { StartPosition = FormStartPosition.Manual, Location = new Point(80, 72) };
            reopened.Show();
            SendMessage(reopened.Handle, 0x0100, (int)Keys.S, 0);
            SendMessage(reopened.Handle, 0x0101, (int)Keys.S, 0);
            LiveSettingsForm panel = reopened.OwnedForms.OfType<LiveSettingsForm>().Single();
            SendMessage(panel.Handle, 0x0101, (int)Keys.Escape, 0);
            if (panel.IsDisposed)
                throw new InvalidDataException("A stray Escape release closed the settings window.");
            if (((TrackBar)panel.Controls["Brightness"]!).Value != 40 ||
                ((TrackBar)panel.Controls["Pulse lookahead"]!).Value != 3 ||
                !((CheckBox)panel.Controls["AdaptiveBlending"]!).Checked ||
                !((CheckBox)panel.Controls["FollowScrolling"]!).Checked ||
                ((TrackBar)panel.Controls["Grid transition"]!).Value != 5 ||
                ((TrackBar)panel.Controls["Smoothing radius"]!).Value != 2 ||
                !((CheckBox)panel.Controls["PulseCorrection"]!).Checked ||
                ((TrackBar)panel.Controls["Target FPS"]!).Value != 15 ||
                !((CheckBox)panel.Controls["AdaptiveDamping"]!).Checked ||
                !((CheckBox)panel.Controls["BezierFeather"]!).Checked ||
                ((TrackBar)panel.Controls["Feather width"]!).Value != 4 ||
                ((TrackBar)panel.Controls["Processing resolution"]!).Value != 0)
                throw new InvalidDataException("A fresh mirror lost the saved settings.");
            ((Button)panel.Controls["Defaults"]!).PerformClick();
            ((Button)panel.Controls["Apply and save"]!).PerformClick();
            if (LiveSettings.Load(settingsPath) != expectedDefaults)
                throw new InvalidDataException("Defaults did not restore the current live preset.");
            reopened.Close();
            File.WriteAllText(settingsPath, "{\"Brightness\":-1}");
            if (LiveSettings.Load(settingsPath) != expectedDefaults)
                throw new InvalidDataException("An invalid setting should fall back to defaults.");
            if (new LiveSettings().ProcessingSize(new Size(1600, 2560)) != new Size(600, 960) ||
                new LiveSettings { MaxEdge = 0 }.ProcessingSize(new Size(2560, 1600)) != new Size(2560, 1600))
                throw new InvalidDataException("Unexpected portrait or native processing dimensions.");
            Console.WriteLine("Live settings checks passed.");
        }
        finally
        {
            File.Delete(settingsPath);
            File.Delete(failurePath);
        }

        Task WaitForBoundary() => WaitFor(() => Level(415, 150) is >= 9 and <= 12 &&
            Level(416, 150) is >= 26 and <= 30, "aligned client pixels on both sides of x=416");

        async Task WaitFor(Func<bool> ready, string condition)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(12))
            {
                await Task.Delay(40);
                ReadWindow();
                if (ready())
                    return;
            }
            throw new TimeoutException($"Missing {condition} in the live region. Title={mirror.Text}, modifiers={Control.ModifierKeys}, " +
                $"client={mirror.RectangleToScreen(mirror.ClientRectangle)}, sample={sample.GetPixel(80, 78)}, log={File.Exists(failurePath)}.");
        }
    }

    private static void CheckAdaptiveBlend()
    {
        Size size = new(17, 1);
        LiveSettings settings = new() { Brightness = 40, SmoothingSteps = 1, LookaheadSteps = 1, AdaptiveBlending = true, PulseCorrection = true };
        AdaptiveBlend blend = new(size, settings);
        PulseCorrection pulses = new(size, settings);
        byte[] dark = new byte[size.Width * 3];
        byte[] full = new byte[dark.Length];
        Array.Fill(full, (byte)40);
        // A pulse on a static background should preserve the full blend even
        // during the gradual rise before the flash and fall after it.
        foreach (int peak in new[] { 46, 96 })
        {
            for (int i = -10; i <= 10; i++)
            {
                byte[] reference = (byte[])full.Clone();
                reference[0] += (byte)Math.Max(0, 5 - Math.Abs(i));
                byte[] sample = (byte[])full.Clone();
                if (i == 0)
                    sample[0] = (byte)peak;
                if (!blend.Apply(reference, sample, null).AsSpan().SequenceEqual(reference))
                    throw new InvalidDataException("Adaptive blending sharpened an isolated pulse.");
            }
        }

        // A weak alternating signal can sit below the large-change threshold.
        for (int i = 0; i < 16; i++)
        {
            byte[] sample = (byte[])full.Clone();
            sample[0] = (byte)(i % 2 == 0 ? 36 : 44);
            if (!blend.Apply(full, sample, null).AsSpan().SequenceEqual(full))
                throw new InvalidDataException("Repeated small reversals were mistaken for steady motion.");
        }

        // Build up gentle motion. Moving one pixel must not affect its neighbor.
        for (int i = 28; i <= 40; i++)
        {
            pulses.Observe(dark);
            byte[] sample = new byte[full.Length];
            Array.Fill(sample, (byte)i);
            if (!blend.Apply(sample, (byte[])sample.Clone(), pulses).AsSpan().SequenceEqual(sample))
                throw new InvalidDataException("Identical inputs must stay identical.");
        }
        byte[] center = (byte[])full.Clone();
        center[0] = 46;
        center[1] = 34;
        center[3] = 46;
        center[5] = 80;
        byte[] picture = blend.Apply(full, center, pulses);
        if (picture[0] != 43 || picture[1] != 37 || picture[3] != 40 || picture[5] != 40 || full[0] != 40)
            throw new InvalidDataException("Small motion, sharp color change or the full-blend reference was lost.");

        // A pulse covers half the left cell. Its other half and the clipped
        // right cell should both keep their motion detail.
        byte[] bright = (byte[])dark.Clone();
        bright.AsSpan(0, 8 * 3).Fill(192);
        pulses.Observe(bright);
        pulses.Observe(dark);
        center = (byte[])full.Clone();
        center[0] = center[12 * 3] = center[^1] = 46;
        picture = blend.Apply(full, center, pulses);
        if (picture[0] != 40 || picture[12 * 3] != 43 || picture[^1] != 43)
            throw new InvalidDataException("Pulse protection crossed a cell boundary or failed to suppress detail.");
        pulses.Apply(picture);
        pulses.Observe(dark);
        center = (byte[])full.Clone();
        center[0] = 46;
        if (blend.Apply(full, center, pulses)[0] >= 43)
            throw new InvalidDataException("Detail returned abruptly after a pulse.");
    }

    private static void CheckPulsePixels()
    {
        // Replay the 5.6 neighbor case inside a clipped 4 x 1 corner cell.
        // A one-frame flash, a weaker return, a lasting step and a static pixel.
        Size size = new(20, 17);
        LiveSettings settings = LiveSettings.Defaults;
        PulseCorrection pulse = new(size, settings);
        byte[] raw = new byte[size.Width * size.Height * 3];
        byte[] full = new byte[raw.Length];
        FrameWindow window = new(raw.Length, settings.SmoothingFrames(), settings.PictureDelayFrames());
        int first = size.Width * size.Height - 4;
        int start = first * 3;
        const int rise = 14; // wrap the ring before the event
        for (int n = 0; n < rise + 14; n++)
        {
            Array.Fill(raw, (byte)24);
            if (n == rise)
            {
                raw.AsSpan(start, 3).Fill(252);
                raw.AsSpan(start + 3, 3).Fill(72);
            }
            if (n >= rise)
                raw.AsSpan(start + 6, 3).Fill(72);

            byte[] picture = window.Input;
            for (int p = 0; p < raw.Length; p++)
                picture[p] = (byte)(raw[p] / 2);
            bool ready = pulse.Observe(raw);
            byte[]? center = window.Advance(full);
            if (ready != (center != null))
                throw new InvalidDataException("Pixel masks drifted from the delayed picture.");
            if (!ready)
                continue;

            int t = n - settings.PictureDelayFrames() - rise;
            if (t is -1 or 0 && (!pulse.HoldsPixel(first) || !pulse.HoldsPixel(first + 1)))
                throw new InvalidDataException("A local return lost its leading or peak correction.");
            if (pulse.HoldsPixel(first + 2) || pulse.HoldsPixel(first + 3) || pulse.HoldsPixel(first - 1))
                throw new InvalidDataException("The pulse mask included unrelated motion or crossed the cell edge.");
            byte[] output = pulse.Apply(full);
            if (!output.AsSpan(start + 6, 6).SequenceEqual(full.AsSpan(start + 6, 6)) ||
                (t == 0 && (output[start] != 16 || output[start + 6] != 30)))
                throw new InvalidDataException("The flash escaped correction or its neighbor inherited it.");
        }

        // Two overlapping pulses in one cell. The second returns first. Keep
        // the filtered input flat to isolate the countdown from later recovery.
        PulseCorrection overlap = new(new Size(3, 1), settings);
        byte[] dark = new byte[9], sample = new byte[9];
        for (int n = 0; n < rise + 14; n++)
        {
            Array.Clear(sample);
            if (n >= rise && n < rise + 3) sample.AsSpan(0, 3).Fill(255);
            if (n == rise + 1) sample.AsSpan(3, 3).Fill(255);
            if (!overlap.Observe(sample))
                continue;
            int t = n - settings.PictureDelayFrames() - rise;
            if (overlap.HoldsPixel(0) != (t is >= -1 and <= 3) ||
                overlap.HoldsPixel(1) != (t is >= 0 and <= 2) || overlap.HoldsPixel(2))
                throw new InvalidDataException("Overlapping pulses shared an onset, tail or expiry.");
            overlap.Apply(dark);
        }

        // The bright pixel changes position without a second rise in the mean.
        // Both positions must be covered, while the third pixel stays free.
        PulseCorrection moving = new(new Size(3, 1), settings with { SmoothingSteps = 0, LookaheadSteps = 3 });
        byte[] left = new byte[9], middle = new byte[9];
        left.AsSpan(0, 3).Fill(255);
        middle.AsSpan(3, 3).Fill(255);
        moving.Observe(dark);
        moving.Observe(left);
        moving.Observe(middle);
        moving.Observe(dark);
        moving.Apply(dark);
        moving.Observe(dark);
        if (!moving.HoldsPixel(0) || !moving.HoldsPixel(1) || moving.HoldsPixel(2) ||
            moving.Apply(left)[0] != 2)
            throw new InvalidDataException("A moving pulse lost its starting or intermediate position.");
        moving.Observe(dark);
        if (moving.Apply(middle)[3] != 2)
            throw new InvalidDataException("A moving pulse escaped correction on its second frame.");

        // A short second pulse in the middle must not hide a change of
        // position by the longer pulse on the frame that follows it.
        PulseCorrection nested = new(new Size(3, 1), settings with { SmoothingSteps = 0, LookaheadSteps = 3 });
        byte[] both = new byte[9], right = new byte[9];
        both.AsSpan(0, 6).Fill(255);
        right.AsSpan(6, 3).Fill(255);
        nested.Observe(dark);
        nested.Observe(left);
        nested.Observe(both);
        nested.Observe(right);
        nested.Apply(dark);
        nested.Observe(dark);
        if (nested.HoldsPixel(1) || nested.Apply(left)[0] != 2)
            throw new InvalidDataException("A nested pulse started early or obscured the initial rise.");
        nested.Observe(dark);
        if (nested.Apply(both)[3] != 2)
            throw new InvalidDataException("A nested pulse escaped correction.");
        nested.Observe(dark);
        if (nested.Apply(right)[6] != 2)
            throw new InvalidDataException("Motion after a nested pulse escaped correction.");
    }

    private static void CheckPulseMotion()
    {
        // The bright band crosses x = 48 on sample one. Supply an identical
        // 32-level filtered step in each run to isolate the pulse limiter.
        Size size = new(176, 80);
        LiveSettings settings = LiveSettings.Defaults with { SmoothingSteps = 0 };
        int pixel = 40 * size.Width + 48;

        void DrawBand(byte[] raw, int n, int speed, int width, int vertical, int origin = 48)
        {
            Array.Clear(raw);
            int right = origin + n * speed;
            int left = right - width;
            if (left < size.Width)
                for (int y = 0; y < size.Height; y++)
                {
                    // A pattern travelling with the band makes vertical drift visible.
                    int sourceY = y - n * vertical;
                    byte level = vertical == 0 ? (byte)210 : (byte)(210 + 16 * Math.Sin(sourceY * 0.4));
                    raw.AsSpan(3 * (y * size.Width + left), 3 * Math.Min(width, size.Width - left)).Fill(level);
                }
        }

        int FirstStep(int speed, bool flash = false, int width = 24, int vertical = 0)
        {
            PulseCorrection correction = new(size, settings);
            byte[] raw = new byte[size.Width * size.Height * 3];
            byte[] picture = new byte[raw.Length];
            for (int n = 0; n <= settings.PictureDelayFrames() + 1; n++)
            {
                DrawBand(raw, n, speed, width, vertical);
                if (flash && n == 3)
                    raw.AsSpan(3 * (pixel + 2 * (speed + vertical * size.Width)), 3).Fill(252);
                if (!correction.Observe(raw))
                    continue;
                if (n == settings.PictureDelayFrames())
                {
                    correction.Apply(picture);
                    continue;
                }

                if (!correction.HoldsPixel(pixel))
                    throw new InvalidDataException("A moving pixel lost its pulse hold.");
                picture.AsSpan(pixel * 3, 3).Fill(32);
                return correction.Apply(picture)[pixel * 3];
            }
            throw new InvalidDataException("The moving pulse never reached the delayed picture.");
        }

        if (FirstStep(6) != 24)
            throw new InvalidDataException("Steady translation missed the bounded motion step.");
        if (FirstStep(6, flash: true) != 2 || FirstStep(8) != 2 || FirstStep(7, width: 7) != 2)
            throw new InvalidDataException("A changing highlight, fast edge or brief pulse lost its original damping.");
        if (FirstStep(5, vertical: 2) != 24 || FirstStep(6, vertical: -3) != 24)
            throw new InvalidDataException("Steady oblique movement missed the bounded motion step.");
        if (FirstStep(5, flash: true, vertical: 2) != 2 || FirstStep(7, vertical: 4) != 2)
            throw new InvalidDataException("A moving highlight or a fast oblique edge lost its original damping.");

        // The same eight-pixel step can qualify later in a stream. The
        // leading edge crosses x = 64 at sample 3, with two prior frames.
        LiveSettings blended = settings with { SmoothingSteps = 1 };
        int FastStep(int speed, int vertical = 0, bool lateStart = false, bool flash = false,
            bool split = false, bool rebound = false)
        {
            PulseCorrection correction = new(size, blended);
            byte[] raw = new byte[size.Width * size.Height * 3];
            byte[] picture = new byte[raw.Length];
            // With an eight-pixel head start, the same cell brightens on
            // samples 2 and 3. Its second rise lasts only two samples.
            int edge = split ? 72 : 64;
            int target = 40 * size.Width + edge;
            for (int n = 0; n <= blended.PictureDelayFrames() + 2; n++)
            {
                DrawBand(raw, n, speed, 36, vertical, edge - 2 * speed);
                if (lateStart && n == 1)
                    Array.Clear(raw);
                if (flash && n == 5)
                    raw.AsSpan(3 * (target + 2 * (speed + vertical * size.Width)), 3).Fill(252);
                // At eight pixels per sample the cell drops on sample 8.
                if (rebound && n == 9)
                    raw.AsSpan(3 * target, 3).Fill(252);
                if (!correction.Observe(raw))
                    continue;
                if (n < blended.PictureDelayFrames() + 2)
                {
                    correction.Apply(picture);
                    continue;
                }
                picture.AsSpan(3 * target, 3).Fill(32);
                return correction.Apply(picture)[3 * target];
            }
            throw new InvalidDataException("The fast band never reached the delayed picture.");
        }

        if (FastStep(8) != 24 || FastStep(10, -3) != 24 || FastStep(12) != 24)
            throw new InvalidDataException("A steady fast path missed its motion step.");
        if (FastStep(8, lateStart: true) != 2 || FastStep(10, -3, flash: true) != 2 || FastStep(13) != 2)
            throw new InvalidDataException("Missing history, a moving flash or excessive speed bypassed damping.");
        if (FastStep(12, split: true) != 24 || FastStep(12, flash: true, split: true) != 2)
            throw new InvalidDataException("A second rise lost the fast path or admitted a changing highlight.");
        if (FastStep(8, rebound: true) != 2)
            throw new InvalidDataException("A new rise in the blend tail propped up the old moving object.");

        // Five matching samples after entering the window cannot establish
        // that this particular light was already there before the rise.
        bool EntersFromEdge(int x)
        {
            Size strip = new(96, 1);
            PulseMap map = new(strip, 24, 6, trackPixels: true);
            PulseMotion motion = new(12, 0);
            for (int t = -2; t <= 5; t++)
            {
                byte[] raw = new byte[strip.Width * 3];
                int position = x + (t - 2) * motion.X;
                if ((uint)position < strip.Width)
                    raw.AsSpan(position * 3, 3).Fill(255);
                map.Measure(raw);
            }
            return motion.Carries(map, strip, 1, 4, x, 0, 2, 255);
        }
        if (EntersFromEdge(32) || !EntersFromEdge(44))
            throw new InvalidDataException("A clipped fast path lost its pre-rise visibility requirement.");

        // The (5, 2) band leaves the cell on sample 8. A new flash at the
        // original pixel is too small to cause another rise in the cell mean.
        foreach (int duration in new[] { 1, 2 })
        {
            PulseCorrection correction = new(size, blended);
            byte[] raw = new byte[size.Width * size.Height * 3];
            byte[] picture = new byte[raw.Length];
            for (int n = 0; n <= blended.PictureDelayFrames() + 8; n++)
            {
                DrawBand(raw, n, 5, 24, 2);
                if (n >= 8 && n < 8 + duration)
                    raw.AsSpan(3 * pixel, 3).Fill(252);
                // A third pixel reveals a different background after the edge.
                if (n >= 8)
                    raw.AsSpan(3 * (pixel + 2), 3).Fill(n == 8 ? (byte)252 : (byte)144);
                if (!correction.Observe(raw))
                    continue;

                int t = n - blended.PictureDelayFrames();
                // Supply identical steps to all three pixels.
                // The centered blend first sees sample 8 at picture 7.
                byte step = t switch { 1 or 7 => 32, 8 => 64, _ => 0 };
                picture.AsSpan(3 * pixel, 9).Fill(step);
                byte[] shown = correction.Apply(picture);
                if (t == 1 && shown[3 * pixel] != 24)
                    throw new InvalidDataException("A later flash slowed the earlier steady motion.");
                if (t == 7 && (shown[3 * pixel] != 2 || shown[3 * (pixel + 1)] != 24))
                    throw new InvalidDataException("A trailing flash inherited motion speed or slowed its neighbor.");
                if (t == 7 && shown[3 * (pixel + 2)] != 24)
                    throw new InvalidDataException("A different background was mistaken for a local return.");
                if (t == 8 && shown[3 * pixel] != 4)
                    throw new InvalidDataException("A trailing flash lost its hold at the peak.");
            }
        }
    }

    private static void CheckLocalRecovery()
    {
        LiveSettings settings = new() { TargetFps = 25, Brightness = 40, AdaptiveDamping = true,
            PulseCorrection = true, SmoothingSteps = 1, LookaheadSteps = 1 };
        PulseCorrection pulse = new(new Size(3, 1), settings);
        byte[] dark = new byte[9], high = new byte[9];
        Array.Fill(high, (byte)255);
        pulse.Observe(dark);
        pulse.Observe(high);
        pulse.Apply(dark);

        // All three pixels share a cell. Only the first has a suppressed channel.
        pulse.Observe(dark);
        byte[] first = pulse.Apply([60, 0, 0, 0, 0, 0, 0, 0, 0]);
        if (first[0] != 2)
            throw new InvalidDataException("A confirmed pulse lost its rise limit.");
        pulse.Observe(dark);
        byte[] tail = pulse.Apply([60, 0, 0, 0, 0, 0, 20, 20, 20]);
        if (tail[0] != 2 || tail[6] != 4)
            throw new InvalidDataException("A new rise bypassed the falling blend tail.");

        pulse.Observe(high);
        byte[] motion = pulse.Apply([60, 24, 24, 30, 30, 30, 0, 0, 0]);
        if (!motion.AsSpan().SequenceEqual(new byte[] { 6, 4, 4, 30, 30, 30, 0, 0, 0 }))
            throw new InvalidDataException("Recovery must keep a lagging pixel together and release its neighbor.");
        pulse.Observe(dark);
        byte[] repeat = pulse.Apply([80, 44, 44, 80, 80, 80, 80, 80, 80]);
        if (repeat[0] != 8 || repeat[3] != 32 || repeat[6] != 2)
            throw new InvalidDataException("A second pulse must immediately cover the entire cell again.");
    }

    private static void CheckFrameWindow()
    {
        // Independent reference. Recompute both averages from scratch, repeating
        // the first sample on the left. Include ties, maximum radius and ring wraps.
        foreach ((int radius, int delay) in new[] { (1, 1), (2, 5), (5, 17), (12, 12), (60, 60) })
        {
            // Exercise full vector groups and a clipped tail, plus a scalar-only case.
            int bytes = radius == 1 ? 9 : 99;
            FrameWindow window = new(bytes, radius, delay);
            byte[] full = new byte[bytes];
            int count = 3 * (delay + 1);
            byte[][] source = new byte[count][], middle = new byte[count][];
            Random random = new(54);

            byte Mean(byte[][] input, int last, int p)
            {
                int sum = 0;
                for (int k = 0; k <= radius; k++)
                    sum += input[Math.Max(0, last - k)][p];
                return (byte)Math.Round(sum / (radius + 1.0), MidpointRounding.AwayFromZero);
            }

            for (int n = 0; n < count; n++)
            {
                source[n] = new byte[bytes];
                random.NextBytes(source[n]);
                source[n][0] = 255;
                source[n][1] = (byte)(n % 2);
                middle[n] = new byte[bytes];
                for (int p = 0; p < bytes; p++)
                    middle[n][p] = Mean(source, n, p);

                source[n].CopyTo(window.Input, 0);
                byte[]? center = window.Advance(full);
                if ((center != null) != (n >= delay))
                    throw new InvalidDataException("Adaptive window started on the wrong capture.");
                if (center == null)
                    continue;
                if (!center.AsSpan().SequenceEqual(source[n - delay]))
                    throw new InvalidDataException("The center picture is out of sync.");
                for (int p = 0; p < bytes; p++)
                    if (full[p] != Mean(middle, n - delay + radius, p))
                        throw new InvalidDataException($"Blend mismatch at radius {radius}, capture {n}.");
                Array.Fill(center, (byte)239); // AdaptiveBlend is allowed to reuse this slot.
            }
        }
    }

    private static void CheckLiveTiming()
    {
        Size size = new(1, 1);
        LiveSettings settings = new() { TargetFps = 25, SmoothingSteps = 2, LookaheadSteps = 5,
            Brightness = 65, AdaptiveBlending = true, AdaptiveDamping = true, PulseCorrection = true };
        string Graph(LiveSettings profile) => LiveCapture.Filter(size, size, profile, rawDiagnostic: false);

        string graph = Graph(settings);
        if (settings.PictureDelayFrames() != 5 || !graph.Contains("libplacebo=") ||
            !graph.EndsWith("[picture][sample]vstack=inputs=2:shortest=1") ||
            graph.Contains("tmix=") || graph.Contains("tpad=") || graph.Contains("trim="))
            throw new InvalidDataException("Adaptive capture must send only the newest shaded and raw pictures.");
        string diagnostic = LiveCapture.Filter(size, size, settings, rawDiagnostic: true);
        if (diagnostic.Contains("libplacebo=") || diagnostic.Contains("vstack=") || !diagnostic.EndsWith("format=bgr24"))
            throw new InvalidDataException("Raw maps should receive a single unfiltered picture.");
        LiveSettings noBlend = settings with { SmoothingSteps = 0 };
        if (noBlend.UsesAdaptiveBlending() || Graph(noBlend).Contains("tmix=") ||
            !Graph(noBlend).Contains("tpad=start=5:") || noBlend.PictureDelayFrames() != 5)
            throw new InvalidDataException("Detection must work without averaging or sending a second picture.");
        LiveSettings noPulse = settings with { PulseCorrection = false };
        if (noPulse.PictureDelayFrames() != 2 || !Graph(noPulse).EndsWith("dithering=none,format=bgr24") ||
            Graph(noPulse) != Graph(noPulse with { LookaheadSteps = 20 }))
            throw new InvalidDataException("The diagnostic lookahead changed the normal picture.");
        LiveSettings fixedBlend = settings with { AdaptiveBlending = false };
        if (!Graph(fixedBlend).Contains("tpad=start=3:start_mode=clone,setpts=N,tmix=frames=3,tmix=frames=3[picture]") ||
            !Graph(fixedBlend with { PulseCorrection = false }).EndsWith("tmix=frames=3,tmix=frames=3,trim=start_frame=2"))
            throw new InvalidDataException("Fixed blending must keep its original FFmpeg alignment.");

        // Smoothing longer than detection. The first rise returns too late for a one-frame search.
        LiveSettings shortSearch = settings with { LookaheadSteps = 1 };
        PulseCorrection aligned = new(size, shortSearch);
        byte[] dark = [0, 0, 0], high = [255, 255, 255];
        if (aligned.Observe(dark) || aligned.Observe(high) || !aligned.Observe(high) ||
            !aligned.Observe(dark) || aligned.HoldsRegion(0))
            throw new InvalidDataException("The extra smoothing frame extended the pulse search.");
        PulseCorrection brief = new(size, shortSearch);
        brief.Observe(dark);
        brief.Observe(high);
        if (!brief.Observe(dark) || brief.HoldsRegion(0) || !brief.Observe(dark) || !brief.HoldsRegion(0))
            throw new InvalidDataException("A brief pulse must stay aligned to the delayed picture.");

        PulseCorrection buffered = new(size, shortSearch with { SmoothingSteps = 4 });
        foreach (byte[] input in new[] { dark, dark, dark, dark, high })
            buffered.Observe(input);
        buffered.Apply(dark);
        buffered.Observe(dark);
        if (!buffered.HoldsRegion(0))
            throw new InvalidDataException("A known return in the smoothing buffer should cover the early rise.");

        LiveSettings quick = settings with { TransitionMs = 250 };
        AdaptiveDamping slow = new(size, settings), fast = new(size, quick);
        slow.Apply(dark);
        fast.Apply(dark);
        if (slow.Apply(high)[0] != 7 || fast.Apply(high)[0] != 27 ||
            quick.PulseReleaseStep() != settings.PulseReleaseStep() || Graph(quick) != graph)
            throw new InvalidDataException("Grid speed must change independently of the blend and pulse recovery.");

        // The centered picture already contains the upcoming pulse two frames before its raw rise.
        PulseCorrection early = new(size, quick);
        foreach (byte[] input in new[] { dark, dark, dark, high, dark, dark })
            early.Observe(input);
        early.Apply(dark);
        early.Observe(dark);
        if (!early.HoldsRegion(0) || early.Apply([24, 24, 24])[0] != 3)
            throw new InvalidDataException("A fast grid exposed the leading edge of a confirmed pulse.");
    }

    private static void CheckScrolling()
    {
        Size size = new(97, 81);
        LiveSettings settings = new() { Brightness = 65, AdaptiveBlending = true, FollowScrolling = true };
        byte[] reference = new byte[size.Width * size.Height * 3];
        Array.Fill(reference, (byte)40);
        byte[] output = new byte[reference.Length];
        // A reproducible texture with unique positions in both directions.
        byte[] texture = new byte[160 * 160];
        new Random(41).NextBytes(texture);
        byte[] Page(int dx, int dy)
        {
            byte[] page = new byte[reference.Length];
            for (int y = 0; y < size.Height; y++)
            for (int x = 0; x < size.Width; x++)
            {
                byte ink = texture[(y + dy) * 160 + x + dx] > 170 ? (byte)120 : (byte)24;
                page.AsSpan((y * size.Width + x) * 3, 3).Fill(ink);
            }
            return page;
        }

        foreach (Point shift in new Point[] { new(4, 0), new(0, 3) })
        {
            ScrollTracker tracker = new(size, settings);
            PulseCorrection pulses = new(size, settings with { PulseCorrection = true, SmoothingSteps = 1, LookaheadSteps = 1 });
            byte[] dark = new byte[reference.Length];
            byte[] high = new byte[reference.Length];
            for (int y = 16; y < 32; y++)
                high.AsSpan((y * size.Width + 16) * 3, 8 * 3).Fill(192);
            pulses.Observe(dark);
            pulses.Observe(high);
            pulses.Observe(dark);
            byte[] previous = Page(0, 0);
            int p = (32 * size.Width + 32) * 3;
            for (int t = 1; t <= 5; t++)
            {
                byte[] current = Page(shift.X * t, shift.Y * t);
                if (t == 5)
                    current[p + 3] = 160; // Unmatched color change on a moving page.
                tracker.Measure(previous, current, t == 5 ? pulses : null);
                byte[] result = tracker.Restore(reference, current, output);
                if (t <= 2 && !result.AsSpan().SequenceEqual(reference))
                    throw new InvalidDataException("The scroll direction was accepted too early.");
                if (t == 5 && (result[p] != 40 + (current[p] - 40) * 3 / 8 || result[p + 3] != 40))
                    throw new InvalidDataException("Motion detail was lost or a new color was lifted.");
                if (t == 5 && result[(20 * size.Width + 20) * 3] != 40)
                    throw new InvalidDataException("Scrolling overrode a confirmed pulse.");
                int neighbor = (20 * size.Width + 28) * 3;
                if (t == 5 && result[neighbor] != 40 + (current[neighbor] - 40) * 3 / 8)
                    throw new InvalidDataException("A nearby pulse erased unrelated scroll detail.");
                previous = current;
            }
            for (int duplicate = 0; duplicate < 4; duplicate++)
            {
                tracker.Measure(previous, previous, null);
                byte[] result = tracker.Restore(reference, previous, output);
                if ((duplicate == 0 && result[p] == 40) || (duplicate == 3 && result[p] != 40))
                    throw new InvalidDataException("A duplicate lost scroll detail or motion survived a stop.");
            }
            for (int i = 0; i < 8; i++)
            {
                byte[] current = Page(shift.X * (i % 2), shift.Y * (i % 2));
                tracker.Measure(previous, current, null);
                if (!tracker.Restore(reference, current, output).AsSpan().SequenceEqual(reference))
                    throw new InvalidDataException("A reversing pattern was mistaken for a scroll.");
                previous = current;
            }
            if (reference.Any(value => value != 40))
                throw new InvalidDataException("Scroll tracking changed the grid's internal picture.");
        }
    }

    private static void CheckPeakDifference()
    {
        const int stride = 69;
        byte[] left = new byte[3 * stride * 3];
        byte[] right = new byte[left.Length];
        // Full and clipped rows, including widths just below and above 16 packed bytes.
        foreach (int width in new[] { 1, 5, 6, 8, 16, 64 })
        {
            Rectangle tile = new(stride - width, 1, width, 2);
            Array.Clear(left);
            Array.Clear(right);
            right[(tile.Top * stride + tile.Left) * 3 - 1] = 255;
            if (AdaptiveDamping.PeakDifference(left, right, stride, tile) != 0)
                throw new InvalidDataException("The peak scan included a neighboring tile.");
            for (int i = 0; i < width * 3; i++)
            {
                int p = left.Length - 1 - i;
                left[p] = (byte)(100 + i % 156);
                if (AdaptiveDamping.PeakDifference(left, right, stride, tile) != left[p] ||
                    AdaptiveDamping.PeakDifference(right, left, stride, tile) != left[p])
                    throw new InvalidDataException("A packed BGR channel was lost or subtracted in the wrong order.");
                left[p] = 0;
            }
        }
    }

    private static void CheckDamping()
    {
        // Cross a measurement block and two grid band boundaries, including a partial final row.
        Size size = new(513, 129);
        AdaptiveDamping damping = new(size, new LiveSettings()); // 22% at 25 fps gives two levels per frame.
        byte[] black = new byte[size.Width * size.Height * 3];
        byte[] target = new byte[black.Length];
        damping.Apply(black);
        target[0] = target[1] = target[2] = 56;
        target[3] = target[32 * 3] = 2; // Same small change inside and outside the active leaf.
        byte[] shown = damping.Apply(target);
        if (shown[0] != 2 || shown[3] != 1 || shown[32 * 3] != 2 || shown[6] != 0 || target[0] != 56)
            throw new InvalidDataException("A short pulse should slow its own tile and leave other tiles independent.");
        CorrectionMask mask = new(size);
        ReadOnlySpan<byte> levels = mask.Measure(target, shown);
        if (levels[0] != 54 || levels[1] != 1 || levels[2] != 0 || levels[32] != 0)
            throw new InvalidDataException("The mask should report the remaining per-pixel correction after rounding.");
        if (damping.Apply(black).Max() != 0)
            throw new InvalidDataException("The pulse should return to black without a second peak.");

        Array.Fill(target, (byte)56);
        for (int step = 1; step <= 28; step++)
            if (damping.Apply(target).AsSpan().ContainsAnyExcept((byte)(step * 2)))
                throw new InvalidDataException("A lasting uniform change must progress across every clipped tile.");
        if (damping.Apply(black).AsSpan().ContainsAnyExcept((byte)54))
            throw new InvalidDataException("A uniform fall should also be limited.");

        AdaptiveDamping color = new(new Size(1, 1),
            new LiveSettings { Brightness = 100, Color = 100, TargetFps = 10 });
        color.Apply([0, 0, 255]);
        byte[] green = color.Apply([0, 148, 0]);
        if (green[0] != 0 || green[1] is <= 0 or > 26 || green[2] != 229)
            throw new InvalidDataException("A near-equal luminance color change should advance gradually.");

        AdaptiveDamping singleStep = new(new Size(3, 1), new LiveSettings { TargetFps = 60 });
        singleStep.Apply([0, 56, 20, 1, 50, 0, 55, 55, 20]);
        byte[] goal = [56, 0, 20, 0, 51, 0, 55, 56, 18];
        byte[] next = singleStep.Apply(goal);
        if (!next.AsSpan().SequenceEqual(new byte[] { 1, 55, 20, 0, 51, 0, 55, 56, 19 }))
            throw new InvalidDataException("One-level damping must advance only changed channels by one.");

        CorrectionMaskView view = new(new Size(3, 1), 22);
        if (!view.Render(goal, next).AsSpan().SequenceEqual(new byte[] { 55, 55, 55, 0, 0, 0, 1, 1, 1 }))
            throw new InvalidDataException("The one-step path must show the strongest remaining channel in gray.");
        if (view.Render(goal, goal).Max() != 0 || singleStep.Apply(goal)[0] != 2)
            throw new InvalidDataException("The mask must clear without altering the filtered history.");
        foreach (int brightness in new[] { 4, 100 })
        {
            CorrectionMaskView capped = new(new Size(1, 1), brightness);
            if (capped.Render([0, 255, 0], [0, 0, 0]).Max() != Math.Min(56, 255 * brightness / 100))
                throw new InvalidDataException("The correction mask must respect both display limits.");
        }
    }

    private static void CheckFeather()
    {
        // The high-change square ends at both a root boundary and a parallel band boundary.
        Size size = new(77, 73);
        LiveSettings settings = new() { Brightness = 40, TargetFps = 25, AdaptiveDamping = true };
        AdaptiveDamping plain = new(size, settings);
        AdaptiveDamping soft = new(size, settings with { FeatherPixels = 4 });
        byte[] frame = new byte[size.Width * size.Height * 3];
        plain.Apply(frame);
        soft.Apply(frame);
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x < size.Width; x++)
            frame[(y * size.Width + x) * 3 + 2] = (byte)(x < 64 && y < 64 ? 96 : 4);

        byte[] baseline = plain.Apply(frame);
        byte[] result = soft.Apply(frame);
        for (int p = 0; p < frame.Length; p++)
            if (result[p] > baseline[p])
                throw new InvalidDataException("Feathering weakened a limit or changed a stationary channel.");

        int Red(int x, int y) => result[(y * size.Width + x) * 3 + 2];
        if (Red(63, 63) != 4 || Red(64, 64) != 1 || Red(76, 72) != 4)
            throw new InvalidDataException("Unexpected correction at the peak, diagonal or clipped edge.");
        CorrectionMask mask = new(size);
        ReadOnlySpan<byte> levels = mask.Measure(frame, result);
        for (int i = 0; i < 4; i++)
            if (Red(64 + i, 20) != i + 1 || Red(20, 64 + i) != i + 1 ||
                levels[(64 + i) * size.Width + 20] != 3 - i)
                throw new InvalidDataException("Expected a four-pixel falloff across both edges and in the mask.");

        for (int i = 0; i < 24; i++)
            soft.Apply(frame);
        if (!result.AsSpan().SequenceEqual(frame))
            throw new InvalidDataException("Feathered changes should settle without leaving a permanent seam.");
    }

    private static void CheckBezierFeather()
    {
        // One active contour cell produces four Bézier turns and no straight segments.
        Size size = new(77, 73);
        LiveSettings settings = new() { Brightness = 70, TargetFps = 60, AdaptiveDamping = true, FeatherPixels = 4 };
        AdaptiveDamping smooth = new(size, settings);
        AdaptiveDamping curved = new(size, settings with { BezierFeather = true });
        byte[] start = new byte[size.Width * size.Height * 3];
        byte[] target = new byte[start.Length];
        for (int p = 0; p < start.Length; p += 3)
        {
            start[p + 1] = 96;
            target[p] = 3;
            target[p + 1] = 93;
            target[p + 2] = start[p + 2] = 23;
        }
        int peak = (63 * size.Width + 63) * 3;
        target[peak] = 96;
        target[peak + 1] = 0;
        smooth.Apply(start);
        curved.Apply(start);
        byte[] baseline = smooth.Apply(target);
        byte[] result = curved.Apply(target);
        bool slowed = false;
        for (int p = 0; p < result.Length; p += 3)
        {
            if (result[p] < 1 || result[p] > baseline[p] || result[p + 1] > 95 ||
                result[p + 1] < baseline[p + 1] || result[p + 2] != 23)
                throw new InvalidDataException("A contour must only slow a moving channel toward its own target.");
            slowed |= result[p] < baseline[p];
        }
        if (!slowed || result[peak] != 3 || result[peak + 1] != 93 || result[^3] != 3)
            throw new InvalidDataException("Expected a local change beside the curve with the peak and far corner intact.");

        for (int i = 1; i < 32; i++)
            curved.Apply(target);
        if (!result.AsSpan().SequenceEqual(target))
            throw new InvalidDataException("A curved boundary left a permanent trail.");
        for (int p = 0; p < target.Length; p += 3)
            target[p] += 3;
        if (!curved.Apply(target).AsSpan().SequenceEqual(target))
            throw new InvalidDataException("A vanished contour must not slow the next small change.");
    }

    private static void CheckContours()
    {
        Size size = new(29, 25);
        CorrectionMaskView view = new(size, 100);
        byte[] target = new byte[size.Width * size.Height * 3];
        byte[] damped = new byte[target.Length];
        byte[] image = view.Render(target, damped, true);
        bool Cyan(int x, int y)
        {
            int p = (y * size.Width + x) * 3;
            return image[p] == image[p + 1] && image[p] > image[p + 2];
        }

        if (image.Max() != 0)
            throw new InvalidDataException("An empty mask should have no outlines.");
        target[(10 * size.Width + 10) * 3] = 1;
        byte[] plain = (byte[])view.Render(target, damped).Clone();
        image = view.Render(target, damped, true);
        if (!Cyan(8, 10) || !Cyan(12, 10) || !Cyan(10, 8) || !Cyan(10, 12) || Cyan(2, 2))
            throw new InvalidDataException("An isolated one-level correction should get a local outline.");
        if (!view.Render(target, damped).AsSpan().SequenceEqual(plain) || damped.Max() != 0 || target.Max() != 1)
            throw new InvalidDataException("Contours must leave the input, output and plain mask intact.");

        Array.Fill(target, (byte)255);
        for (int y = 8; y < 16; y++)
            target.AsSpan((y * size.Width + 8) * 3, 8 * 3).Clear();
        image = view.Render(target, damped, true);
        if (!Cyan(0, 12) || !Cyan(28, 12) || !Cyan(16, 24) || !Cyan(8, 12) || Cyan(12, 12) ||
            Cyan(4, 4) || image.Max() > 56)
            throw new InvalidDataException("Expected dim contours around a hole and the clipped frame.");

        // Eight-pixel cells make the gap between diagonally touching regions measurable.
        size = new Size(1540, 16);
        view = new CorrectionMaskView(size, 4);
        target = new byte[size.Width * size.Height * 3];
        target[(4 * size.Width + 4) * 3] = target[(12 * size.Width + 12) * 3] = 10;
        image = view.Render(target, new byte[target.Length], true);
        if (!Cyan(7, 7) || !Cyan(9, 9) || Cyan(8, 8) || image.Max() > 10)
            throw new InvalidDataException("Diagonal regions should remain separate at low brightness.");
    }

    private static void CheckGrid()
    {
        Size size = new(131, 129);
        SampleChange[] samples = new SampleChange[size.Width * size.Height];
        AdaptiveGrid grid = new(size);
        Array.Fill(samples, new SampleChange(0.5, 0));
        if (grid.Update(samples, 0).Count != 9)
            throw new InvalidDataException("A uniform rise should leave all nine roots intact.");

        Array.Clear(samples);
        samples[63 * size.Width + 63] = new SampleChange(0.5, 0);
        IReadOnlyList<Rectangle> tiles = grid.Update(samples, 1);
        foreach (int y in new[] { 56, 64 })
        foreach (int x in new[] { 56, 64 })
            if (!tiles.Contains(new Rectangle(x, y, 8, 8)))
                throw new InvalidDataException("All four neighbors should notice a single change at the corner.");

        int[] coverage = new int[samples.Length];
        foreach (Rectangle tile in tiles)
            for (int y = tile.Top; y < tile.Bottom; y++)
                for (int x = tile.Left; x < tile.Right; x++)
                    coverage[y * size.Width + x]++;
        if (coverage.Any(count => count != 1))
            throw new InvalidDataException("Each sample must belong to exactly one leaf, even at clipped edges.");

        Array.Clear(samples);
        if (grid.Update(samples, 250).Count <= 9 || grid.Update(samples, 301).Count != 9)
            throw new InvalidDataException("The grid should hold detail briefly and then merge.");
        samples[20] = new SampleChange(0, 0.2);
        if (grid.Update(samples, 310).Count <= 9)
            throw new InvalidDataException("A localized color change should also split a tile.");

        for (int i = 0; i < samples.Length; i++)
            samples[i] = new SampleChange(i % 2 == 0 ? 0.03 : -0.03, 0);
        if (grid.Update(samples, 700).Count <= 9)
            throw new InvalidDataException("Opposite changes below the peak threshold should split by variance.");

        ChangeMapView view = new(size, 4) { ShowGrid = true };
        byte[] black = new byte[samples.Length * 3];
        if (view.Render(black).Max() is 0 or > 10)
            throw new InvalidDataException("Grid lines should respect the selected brightness.");
        view.ShowGrid = false;
        if (view.Render(black).Max() != 0)
            throw new InvalidDataException("Grid lines must not enter the fading trace.");
    }

    private static void CheckPulses()
    {
        // The last region contains only the bottom-right pixel. It returns at exactly
        // 350 ms, while all three other regions fall one frame too late (400 ms).
        Size size = new(17, 17);
        byte[] dark = new byte[size.Width * size.Height * 3];
        byte[] high = new byte[dark.Length];
        Array.Fill(high, (byte)128);
        byte[] corner = (byte[])high.Clone();
        corner.AsSpan(corner.Length - 3).Clear();

        PulseMap map = new(size, targetFps: 20, lookaheadFrames: 8);
        map.Measure(dark);
        for (int i = 0; i < 8; i++)
            if (map.Measure(i < 7 ? high : corner).ContainsAnyExcept(PulseMark.None))
                throw new InvalidDataException("A pulse was classified before lookahead filled.");
        ReadOnlySpan<PulseMark> marks = map.Measure(dark);
        if (marks[3] != PulseMark.Pulse || marks[..3].ContainsAnyExcept(PulseMark.Sustained))
            throw new InvalidDataException("Returns must stay within their own region and the 350 ms deadline.");
        if (map.Measure(dark).ContainsAnyExcept(PulseMark.None))
            throw new InvalidDataException("The detector repeated a previous rise when the ring wrapped.");

        PulseMap shortMap = new(size, targetFps: 20, lookaheadFrames: 1);
        shortMap.Measure(dark);
        shortMap.Measure(high);
        marks = shortMap.Measure(corner);
        if (marks[3] != PulseMark.Pulse || marks[..3].ContainsAnyExcept(PulseMark.Candidate))
            throw new InvalidDataException("A short window can confirm a pulse but cannot establish a sustained rise.");

        PulseMapView view = new(size, new LiveSettings { Brightness = 4, Color = 0, TargetFps = 20, LookaheadSteps = 10 });
        view.Render(dark);
        for (int i = 0; i < 7; i++)
            view.Render(high);
        view.Render(corner);
        byte[] pixels = view.Render(dark);
        if (pixels.Max() > 10 || pixels[0] != 10 || pixels[2] != 0 ||
            pixels[^1] != 10 || pixels[^2] != 0 || pixels[^3] != 0 || dark.Max() != 0)
            throw new InvalidDataException("Expected dim blue and red marks without modifying the source.");
    }

    private static void CheckPulseTiming()
    {
        // The clipped final column and row still have real neighbors.
        Size size = new(33, 33);
        PulseMap map = new(size, targetFps: 24, lookaheadFrames: 7);
        PulseTiming timing = new(map, 24);
        int[] sample = new int[9];
        PulsePattern At(int cell, int duration)
        {
            Array.Clear(sample);
            sample[cell] = duration;
            return timing.Measure(sample)[cell];
        }

        // Two four-frame hops along a diagonal, across a history wrap.
        for (int i = 0; i <= 8; i++)
        {
            PulsePattern mark = At(i, i % 4 == 0 ? 2 : 0);
            if (mark != (i == 8 ? PulsePattern.Travel : PulsePattern.Unclear))
                throw new InvalidDataException("Spatial timing lost the diagonal trail or marked it too early.");
        }
        for (int i = 0; i < 10; i++) At(0, 0);
        if (At(8, 2) != PulsePattern.Unclear)
            throw new InvalidDataException("An expired trail survived the history wrap.");

        timing = new PulseTiming(map, 24);
        At(2, 1);
        At(3, 1);
        if (At(4, 1) != PulsePattern.Unclear)
            throw new InvalidDataException("Spatial timing crossed a row boundary.");
        timing = new PulseTiming(map, 24);
        At(0, 3);
        At(1, 2);
        if (At(2, 1) != PulsePattern.Unclear)
            throw new InvalidDataException("Staggered rises with a common return looked like travel.");

        // Sequential movement can coincide with a broad flash. Preserve both
        // observations, including the first cells visited in scan order.
        timing = new PulseTiming(map, 24);
        At(0, 2);
        At(1, 2);
        ReadOnlySpan<PulsePattern> mixed = timing.Measure([0, 2, 2, 0, 3, 2, 0, 0, 0]);
        if (mixed[2] != (PulsePattern.Travel | PulsePattern.Together) ||
            mixed[1] != PulsePattern.Together || mixed[4] != PulsePattern.Together ||
            mixed[5] != PulsePattern.Together || mixed[0] != PulsePattern.Unclear)
            throw new InvalidDataException("A simultaneous pulse masked travel or leaked across the square.");
        timing = new PulseTiming(map, 24);
        if (timing.Measure([2, 2, 0, 2, 4, 0, 0, 0, 0]).ContainsAnyExcept(PulsePattern.Unclear))
            throw new InvalidDataException("A shared onset alone should not establish synchrony.");

        // A train of stationary flashes offers many equally spaced timestamps.
        // Picking a different cell from each flash would create a false trail.
        timing = new PulseTiming(map, 24);
        for (int n = 0; n < 15; n++)
        {
            Array.Fill(sample, n % 3 == 0 ? 1 : 0);
            PulsePattern expected = n % 3 == 0 ? PulsePattern.Together : PulsePattern.Unclear;
            if (timing.Measure(sample).ContainsAnyExcept(expected))
                throw new InvalidDataException("Repeated synchronized flashes looked like travel.");
        }

        // Exercise real measurement and painting. A one-column band moves
        // right every sample. The newest column should be cyan, never amber.
        LiveSettings settings = LiveSettings.Defaults with { LookaheadSteps = 1, Brightness = 4, Color = 0 };
        PulseMapView view = new(size, settings, spatial: true);
        byte[] raw = new byte[size.Width * size.Height * 3];
        view.Render(raw);
        for (int x = 0; x < size.Width; x += PulseMap.Cell)
        {
            Array.Clear(raw);
            for (int y = 0; y < size.Height; y++)
                raw.AsSpan((y * size.Width + x) * 3, Math.Min(PulseMap.Cell, size.Width - x) * 3).Fill(192);
            view.Render(raw);
        }
        Array.Clear(raw);
        byte[] image = view.Render(raw);
        if (image.Max() > 10 || image[^3] != 10 || image[^2] == 0 || image[^1] != 0 || raw.Max() != 0)
            throw new InvalidDataException("Expected a dim cyan trail through the clipped corner.");

        view = new PulseMapView(size, settings, spatial: true);
        view.Render(raw);
        Array.Fill(raw, (byte)192);
        view.Render(raw);
        Array.Clear(raw);
        image = view.Render(raw);
        if (image[0] != 0 || image[1] == 0 || image[2] != 10)
            throw new InvalidDataException("A simultaneous flash should be amber in the timing view.");
    }

    private static void CheckPulseOverlay()
    {
        // Smoothing delays the picture by four samples, but only two can be
        // used to find a return. Keep the lead-in and tail free of marks.
        LiveSettings settings = LiveSettings.Defaults with { TargetFps = 25, SmoothingSteps = 4,
            LookaheadSteps = 2, Brightness = 4, Color = 0 };
        Size size = new(17, 17);
        PulseCorrection pulses = new(size, settings);
        PulseOverlay overlay = new(size, settings);
        byte[] raw = new byte[size.Width * size.Height * 3];
        byte[] filtered = new byte[raw.Length];
        Array.Fill(filtered, (byte)8);
        for (int n = 0; n < 13; n++)
        {
            Array.Fill(raw, n is 3 or 4 ? (byte)255 : (byte)0);
            if (!pulses.Observe(raw))
                continue;
            byte[] picture = pulses.Apply(filtered);
            byte[] marked = overlay.Render(picture, raw, pulses.PulseFrames, togetherOnly: true);
            if (picture.AsSpan().ContainsAnyExcept((byte)8))
                throw new InvalidDataException("Overlay wrote into filter history.");
            if (n is 7 or 8)
            {
                int center = (8 * size.Width + 8) * 3;
                if (marked[2] <= marked[1] || marked[1] <= marked[0] || marked.Max() > 10 ||
                    marked[(size.Width + 1) * 3 + 2] != marked[2] ||
                    marked[^1] != marked[2] || marked[center] != 8)
                    throw new InvalidDataException("Expected dim amber corners on the two delayed bright samples.");
            }
            else if (!ReferenceEquals(marked, picture))
                throw new InvalidDataException("An overlay appeared outside its pulse interval.");
        }

        // A hides solitary marks but still needs their timing to identify a
        // later mixed event. The raw scratch buffer must be fully overwritten.
        size = new Size(33, 17);
        overlay = new PulseOverlay(size, LiveSettings.Defaults);
        filtered = new byte[size.Width * size.Height * 3];
        raw = new byte[filtered.Length];
        Array.Fill(raw, (byte)255);
        if (overlay.Render(filtered, raw, [1, 0, 0, 0, 0, 0], true) != filtered ||
            overlay.Render(filtered, raw, [0, 1, 0, 0, 0, 0], true) != filtered)
            throw new InvalidDataException("A solitary mark appeared in the synchronized view.");
        byte[] mixed = overlay.Render(filtered, raw, [0, 1, 1, 0, 1, 1], true);
        int violet = 32 * 3;
        if (mixed.Max() > 56 || mixed[0] != 0 || mixed[violet] <= mixed[violet + 2] ||
            mixed[violet + 2] <= mixed[violet + 1])
            throw new InvalidDataException("Lost the mixed event or exposed a raw sample.");
    }

    private static void CheckPulseCorrection()
    {
        // Two bright frames on the left, a lasting scene change in the clipped right cell.
        Size size = new(17, 1);
        LiveSettings settings = new() { TargetFps = 25, SmoothingSteps = 2, LookaheadSteps = 2, PulseCorrection = true };
        PulseCorrection effect = new(size, settings);
        byte[] dark = new byte[size.Width * 3];
        byte[] high = new byte[dark.Length];
        Array.Fill(high, (byte)192);
        byte[] returned = (byte[])high.Clone();
        returned.AsSpan(0, 16 * 3).Clear();
        if (effect.Observe(dark) || effect.Observe(high) || !effect.Observe(high))
            throw new InvalidDataException("Correction must share the blend's two-frame startup delay.");

        byte[] picture = new byte[dark.Length];
        Array.Fill(picture, (byte)10);
        effect.Apply(picture);
        effect.Observe(returned);
        picture[0] = picture[^1] = 50;
        picture[2] = 5;
        byte[] shown = effect.Apply(picture);
        if (shown[0] != 30 || shown[1] != 10 || shown[2] != 5 || shown[^1] != 50 || picture[0] != 50)
            throw new InvalidDataException("Only a rising channel in the confirmed region should slow.");

        effect.Observe(returned);
        picture[0] = 70;
        if (effect.Apply(picture)[0] != 40)
            throw new InvalidDataException("The second pulse frame lost its correction.");
        effect.Observe(returned);
        picture[0] = 56;
        if (effect.Apply(picture)[0] != 40)
            throw new InvalidDataException("A falling blend tail created a second rise.");
        effect.Observe(returned);
        if (effect.Apply(picture)[0] != 40)
            throw new InvalidDataException("A repeated byte on the falling tail created a second rise.");
        effect.Observe(returned);
        if (effect.Apply(picture)[0] != 42)
            throw new InvalidDataException("A sustained level must start recovering after the blend tail.");
        effect.Observe(returned);
        picture[0] = 10;
        if (!effect.Apply(picture).AsSpan().SequenceEqual(picture))
            throw new InvalidDataException("The correction remained after the return.");

        // Reuse a quiet input buffer before a new pulse in the clipped bottom-right cell.
        Size large = new(641, 481);
        PulseCorrection corner = new(large, settings with { SmoothingSteps = 0, LookaheadSteps = 1 });
        byte[] quiet = new byte[large.Width * large.Height * 3];
        byte[] flash = new byte[quiet.Length];
        flash.AsSpan(flash.Length - 3).Fill(255);
        byte[] filtered = new byte[quiet.Length];
        corner.Observe(quiet);
        corner.Observe(quiet);
        corner.Apply(filtered);
        corner.Observe(flash);
        Array.Fill(filtered, (byte)16);
        corner.Apply(filtered);
        corner.Observe(quiet);
        Array.Fill(filtered, (byte)48);
        byte[] corrected = corner.Apply(filtered);
        if (corrected[^1] != 32 || corrected[^4] != 48 || corrected[0] != 48 || filtered[^1] != 48)
            throw new InvalidDataException("The first pulse after a quiet period lost the previous display or crossed a row.");
    }

    private static void CheckChanges()
    {
        // Opposite changes cancel in an average. Red and green here are nearly equal in luminance.
        byte[] before = [0, 0, 0, 255, 255, 255, 0, 0, 255];
        byte[] after = [255, 255, 255, 0, 0, 0, 0, 148, 0];
        ChangeMap map = new(new Size(3, 1));
        if (map.Measure(before).Span.ContainsAnyExcept(default(SampleChange)))
            throw new InvalidDataException("A fresh map must start empty.");
        ReadOnlySpan<SampleChange> delta = map.Measure(after).Span;
        if (delta[0].LuminanceDelta < 0.99 || delta[1].LuminanceDelta > -0.99 ||
            delta[0].ColorDistance != 0 || delta[1].ColorDistance != 0 ||
            Math.Abs(delta[2].LuminanceDelta) > 0.005 || delta[2].ColorDistance < 0.1)
            throw new InvalidDataException("The map lost a local rise, fall or color change.");
        if (map.Measure(after).Span.ContainsAnyExcept(default(SampleChange)))
            throw new InvalidDataException("A repeated frame must have no measured changes.");

        // The capture reuses the same byte array. Exercise both sides of a worker boundary
        // and a short final block. A pixel that stops changing must lose its old delta.
        const int boundary = 64 * 1024;
        ChangeMap blocks = new(new Size(boundary + 2, 1));
        byte[] reusable = new byte[(boundary + 2) * 3];
        blocks.Measure(reusable);
        reusable.AsSpan((boundary - 1) * 3, 6).Fill(255);
        ReadOnlySpan<SampleChange> rise = blocks.Measure(reusable).Span;
        if (rise[boundary - 1].LuminanceDelta < 0.99 || rise[boundary].LuminanceDelta < 0.99)
            throw new InvalidDataException("The capture buffer replaced the change history.");
        reusable.AsSpan((boundary + 1) * 3, 3).Fill(255);
        ReadOnlySpan<SampleChange> next = blocks.Measure(reusable).Span;
        if (next[..^1].ContainsAnyExcept(default(SampleChange)) || next[^1].LuminanceDelta < 0.99)
            throw new InvalidDataException("An unchanged block or pixel retained its previous change.");

        ChangeMapView view = new(new Size(3, 1), 100);
        view.Render(before);
        byte[] bgr = view.Render(after);
        if (bgr.Max() > 56 || bgr[2] <= bgr[0] || bgr[3] <= bgr[5] || bgr[8] <= bgr[7])
            throw new InvalidDataException("Expected dim amber, cyan and violet markers.");
    }
}
