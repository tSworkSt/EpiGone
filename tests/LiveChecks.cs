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
#:include ../EpiGone.VideoLab/AdaptiveGrid.cs
#:include ../EpiGone.VideoLab/Live/ChangeMapView.cs
#:include ../EpiGone.VideoLab/Live/LiveCapture.cs
#:include ../EpiGone.VideoLab/Live/LiveMirror.cs
#:include ../EpiGone.VideoLab/Live/LiveSettings.cs
#:include ../EpiGone.VideoLab/Live/LiveSettingsForm.cs
using System.Diagnostics;
using System.Runtime.InteropServices;

// Opt-in Windows integration check. Cover a small test patch with the real live mirror.
static class LiveChecks
{
    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint handle, uint message, nint key, nint data);

    [STAThread]
    static void Main()
    {
        CheckChanges();
        CheckGrid();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        string shaders = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "Live")).FullName;
        File.Copy("EpiGone.VideoLab/Live/Dampen.glsl", Path.Combine(shaders, "Dampen.glsl"), true);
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
        using LiveMirror mirror = new(settingsPath) { StartPosition = FormStartPosition.Manual, Location = new Point(80, 72) };
        using Bitmap sample = new(960, 400);
        void Key(Keys key) => SendMessage(mirror.Handle, 0x0101 /* WM_KEYUP */, (int)key, 0);
        void ReadWindow() => mirror.DrawToBitmap(sample, new Rectangle(Point.Empty, mirror.Size));
        int Level(int screenX, int screenY) => sample.GetPixel(screenX - mirror.Left, screenY - mirror.Top).R;

        mirror.Shown += async (_, _) =>
        {
            try
            {
                mirror.ClientSize = new Size(285, 151);
                await Task.Delay(200);
                Key(Keys.Space);
                await WaitFor(() => Level(160, 150) is >= 19 and <= 23, "first muted frame");
                Rectangle client = mirror.RectangleToScreen(mirror.ClientRectangle);
                foreach (int x in new[] { client.Left, client.Right - 1 })
                foreach (int y in new[] { client.Top, client.Bottom - 1 })
                    if (Level(x, y) is < 19 or > 23)
                        throw new InvalidDataException("A native frame should fill the whole client area.");

                // A gentle darkening should cross intermediate levels rather than jump to the end.
                target.BackColor = Color.FromArgb(48, 48, 48);
                await WaitFor(() => Level(160, 150) is >= 14 and <= 18, "intermediate gray");
                await WaitFor(() => Level(160, 150) is >= 9 and <= 12, "settled gray");

                mirror.Location = new Point(212, 80);
                await WaitForBoundary();
                mirror.ClientSize = new Size(669, 241);
                await WaitForBoundary();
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
                Key(Keys.F11);
                if (mirror.FormBorderStyle != FormBorderStyle.None || !mirror.TopMost)
                    throw new InvalidDataException("Expected a topmost fullscreen window.");
                Key(Keys.F11);
                if (mirror.Bounds != previous || mirror.FormBorderStyle != FormBorderStyle.Sizable)
                    throw new InvalidDataException("Fullscreen did not restore the selected rectangle.");
                Key(Keys.Space);
                await WaitForBoundary();
                Color before = sample.GetPixel(544 - mirror.Left, 160 - mirror.Top);
                if (before.R <= before.B)
                    throw new InvalidDataException("Expected a muted tint at the default settings.");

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
                Slider("Smoothing").Value = 0;
                Slider("Target FPS").Value = 15;
                Slider("Processing resolution").Value = 0; // 320 px on the longer side
                if (File.Exists(settingsPath))
                    throw new InvalidDataException("Dragging should not apply or save settings.");
                ((Button)panel.Controls["Apply and save"]!).PerformClick();
                await WaitFor(() => Level(410, 150) is >= 18 and <= 21 &&
                    Level(422, 150) is >= 49 and <= 53, "aligned scaled output at the new brightness");
                Color after = sample.GetPixel(544 - mirror.Left, 160 - mirror.Top);
                if (Math.Abs(after.R - after.B) > 1 || Level(864, 280) < 49 || Level(864, 298) > 1)
                    throw new InvalidDataException("The processing limit changed coverage or color was not removed.");
                LiveSettings saved = LiveSettings.Load(settingsPath);
                if (saved != new LiveSettings { Brightness = 40, Color = 0, SmoothingSteps = 0, MaxEdge = 320, TargetFps = 15 } ||
                    saved.ProcessingSize(new Size(2560, 1600)) != new Size(320, 200))
                    throw new InvalidDataException("Settings did not persist.");
                await WaitFor(() => panel.Controls.OfType<Label>().Any(label => label.Text.EndsWith("fps received")),
                    "measured frame rate");
                Console.WriteLine(panel.Controls.OfType<Label>().Single(label => label.Text.EndsWith("fps received")).Text);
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
                Key(Keys.Escape);
            }
        };
        try
        {
            File.WriteAllText(settingsPath, "{\"Radius\":9}");
            LiveSettings legacy = LiveSettings.Load(settingsPath);
            if (legacy.TargetFps != 25 || legacy.BlendRadius() != 9 ||
                (legacy with { TargetFps = 50 }).BlendRadius() != 18 ||
                (legacy with { TargetFps = 10, SmoothingSteps = 1 }).BlendRadius() != 1)
                throw new InvalidDataException("FPS should preserve the requested smoothing duration to the nearest frame.");
            File.Delete(settingsPath);
            target.Show();
            Application.Run(mirror);
            if (Environment.ExitCode != 0)
                return;
            using LiveMirror reopened = new(settingsPath) { StartPosition = FormStartPosition.Manual, Location = new Point(80, 72) };
            reopened.Show();
            SendMessage(reopened.Handle, 0x0101, (int)Keys.S, 0);
            LiveSettingsForm panel = reopened.OwnedForms.OfType<LiveSettingsForm>().Single();
            if (((TrackBar)panel.Controls["Brightness"]!).Value != 40 ||
                ((TrackBar)panel.Controls["Target FPS"]!).Value != 15 ||
                ((TrackBar)panel.Controls["Processing resolution"]!).Value != 0)
                throw new InvalidDataException("A fresh mirror lost the saved settings.");
            ((Button)panel.Controls["Defaults"]!).PerformClick();
            ((Button)panel.Controls["Apply and save"]!).PerformClick();
            if (LiveSettings.Load(settingsPath) != new LiveSettings())
                throw new InvalidDataException("Defaults did not restore the strict preset.");
            reopened.Close();
            File.WriteAllText(settingsPath, "{\"Brightness\":-1}");
            if (LiveSettings.Load(settingsPath) != new LiveSettings())
                throw new InvalidDataException("An invalid setting should fall back to defaults.");
            if (new LiveSettings().ProcessingSize(new Size(1600, 2560)) != new Size(600, 960) ||
                new LiveSettings { MaxEdge = 0 }.ProcessingSize(new Size(2560, 1600)) != new Size(2560, 1600))
                throw new InvalidDataException("Unexpected portrait or native processing dimensions.");
            Console.WriteLine("Live settings checks passed.");
        }
        finally
        {
            File.Delete(settingsPath);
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
            throw new TimeoutException($"Missing {condition} in the live region.");
        }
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

    private static void CheckChanges()
    {
        // Opposite changes cancel in an average. Red and green here are nearly equal in luminance.
        byte[] before = [0, 0, 0, 255, 255, 255, 0, 0, 255];
        byte[] after = [255, 255, 255, 0, 0, 0, 0, 148, 0];
        ChangeMap map = new(new Size(3, 1));
        if (map.Measure(before).ContainsAnyExcept(default(SampleChange)))
            throw new InvalidDataException("A fresh map must start empty.");
        ReadOnlySpan<SampleChange> delta = map.Measure(after);
        if (delta[0].LuminanceDelta < 0.99 || delta[1].LuminanceDelta > -0.99 ||
            delta[0].ColorDistance != 0 || delta[1].ColorDistance != 0 ||
            Math.Abs(delta[2].LuminanceDelta) > 0.005 || delta[2].ColorDistance < 0.1)
            throw new InvalidDataException("The map lost a local rise, fall or color change.");
        if (map.Measure(after).ContainsAnyExcept(default(SampleChange)))
            throw new InvalidDataException("A repeated frame must have no measured changes.");

        ChangeMapView view = new(new Size(3, 1), 100);
        view.Render(before);
        byte[] bgr = view.Render(after);
        if (bgr.Max() > 56 || bgr[2] <= bgr[0] || bgr[3] <= bgr[5] || bgr[8] <= bgr[7])
            throw new InvalidDataException("Expected dim amber, cyan and violet markers.");
    }
}
