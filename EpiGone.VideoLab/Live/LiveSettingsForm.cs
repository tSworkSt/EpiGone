using System.Diagnostics;

// An owned tool window stays accessible even when the mirror is fullscreen.
sealed class LiveSettingsForm : Form
{
    private readonly TrackBar brightness, color, smoothing, resolution, targetFps, feather;
    private readonly CheckBox adaptive;
    private readonly Label summary, feedback, rate;
    private readonly Stopwatch interval = new();
    private int frames;
    private readonly Action<LiveSettings> apply;

    public LiveSettingsForm(LiveSettings current, Action<LiveSettings> apply)
    {
        SuspendLayout();
        this.apply = apply;
        Text = "EpiGone    /    Live settings";
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(360, 580);
        BackColor = Color.FromArgb(25, 30, 36);
        ForeColor = Color.FromArgb(211, 221, 231);

        summary = Caption("", 18, 12, 178);
        rate = Caption("No frames yet", 196, 12, 146);
        rate.TextAlign = ContentAlignment.MiddleRight;
        brightness = Slider("Brightness", 44, 1, 100, value => $"{value}%");
        color = Slider("Color", 110, 0, 100, value => $"{value}%");
        smoothing = Slider("Smoothing", 176, 0, LiveSettings.MaxSteps,
            value => value == 0 ? "Off" : $"{value * LiveSettings.StepMs} ms");
        resolution = Slider("Processing resolution", 242, 0, LiveSettings.Limits.Length - 1,
            index => LiveSettings.Limits[index] == 0 ? "Native" : $"{LiveSettings.Limits[index]} px max");
        targetFps = Slider("Target FPS", 308, LiveSettings.MinFps, LiveSettings.MaxFps, value => $"{value} fps");

        adaptive = new CheckBox
        {
            Name = "AdaptiveDamping", Text = "Adaptive grid damping",
            Bounds = new Rectangle(18, 374, 324, 26)
        };
        Controls.Add(adaptive);
        feather = Slider("Feather width", 406, 0, LiveSettings.MaxFeather,
            value => value == 0 ? "Off" : $"{value} px");
        feedback = Caption("", 18, 474, 324);
        feedback.Height = 42;
        feedback.ForeColor = Color.FromArgb(164, 183, 197);
        Button defaults = Command("Defaults", 18, 114, Color.FromArgb(51, 61, 72));
        defaults.Click += (_, _) => SetValues(new LiveSettings());
        Button save = Command("Apply and save", 182, 160, Color.FromArgb(34, 101, 100));
        save.Click += (_, _) => Save();
        AcceptButton = save;

        brightness.ValueChanged += LimitColor;
        color.ValueChanged += LimitColor;
        adaptive.CheckedChanged += (_, _) => ShowChanges();
        foreach (TrackBar slider in new[] { brightness, color, smoothing, resolution, targetFps, feather })
            slider.ValueChanged += (_, _) => ShowChanges();
        SetValues(current);
        ResumeLayout(true);
    }

    private void LimitColor(object? sender, EventArgs e)
    {
        // Keep the 0–100 scale fixed so a given percentage always has the same position.
        if (color.Value > brightness.Value)
            color.Value = brightness.Value;
    }

    private Label Caption(string text, int x, int y, int width)
    {
        Label label = new() { Text = text, Bounds = new Rectangle(x, y, width, 24),
            TextAlign = ContentAlignment.MiddleLeft };
        Controls.Add(label);
        return label;
    }

    private TrackBar Slider(string name, int top, int minimum, int maximum, Func<int, string> format)
    {
        Caption(name, 18, top, 200);
        Label value = Caption("", 220, top, 122);
        value.ForeColor = Color.FromArgb(115, 215, 200);
        value.TextAlign = ContentAlignment.MiddleRight;
        TrackBar slider = new()
        {
            Name = name, AccessibleName = name, Minimum = minimum, Maximum = maximum,
            TickStyle = TickStyle.None, AutoSize = false, Bounds = new Rectangle(10, top + 26, 340, 32),
            LargeChange = maximum > 25 ? 5 : 1
        };
        slider.ValueChanged += (_, _) => value.Text = format(slider.Value);
        value.Text = format(slider.Value);
        Controls.Add(slider);
        return slider;
    }

    private Button Command(string name, int left, int width, Color backColor)
    {
        Button button = new() { Text = name, Name = name, BackColor = backColor, FlatStyle = FlatStyle.Flat,
            Bounds = new Rectangle(left, 524, width, 36) };
        button.FlatAppearance.BorderSize = 0;
        Controls.Add(button);
        return button;
    }

    private void SetValues(LiveSettings settings)
    {
        brightness.Value = settings.Brightness;
        color.Value = settings.Color;
        smoothing.Value = settings.SmoothingSteps;
        resolution.Value = Array.IndexOf(LiveSettings.Limits, settings.MaxEdge);
        targetFps.Value = settings.TargetFps;
        adaptive.Checked = settings.AdaptiveDamping;
        feather.Value = settings.FeatherPixels;
        ShowChanges();
    }

    private LiveSettings Values() => new()
    {
        Brightness = brightness.Value, Color = color.Value, SmoothingSteps = smoothing.Value,
        MaxEdge = LiveSettings.Limits[resolution.Value], TargetFps = targetFps.Value,
        AdaptiveDamping = adaptive.Checked, FeatherPixels = feather.Value
    };

    private void ShowChanges()
    {
        UpdateSummary();
        LiveSettings preview = Values();
        feather.Enabled = preview.AdaptiveDamping && preview.DampingStep() > 1;
        feedback.Text = preview.AdaptiveDamping && !feather.Enabled
            ? "Feathering is inactive at one level per frame."
            : $"Color limit {brightness.Value}%. Blend delay ~{preview.NominalDelayMs()} ms at {targetFps.Value} fps.";
    }

    public void UpdateSummary()
    {
        if (Owner == null)
            return;
        Size size = Values().ProcessingSize(Owner.ClientSize);
        summary.Text = $"{size.Width} × {size.Height} px";
    }

    public void ResetRate()
    {
        interval.Reset();
        frames = 0;
        rate.Text = "No frames yet";
    }

    public void FrameReceived()
    {
        if (!interval.IsRunning)
        {
            interval.Start();
            return;
        }
        frames++;
        if (interval.ElapsedMilliseconds < 1000)
            return;
        rate.Text = $"{frames / interval.Elapsed.TotalSeconds:0.0} fps received";
        frames = 0;
        interval.Restart();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        UpdateSummary();
    }

    private void Save()
    {
        try
        {
            apply(Values());
            feedback.Text = "Saved for future live sessions.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            feedback.Text = "Could not save settings. See the console for details.";
            Console.Error.WriteLine(error);
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode is Keys.Escape or Keys.S)
            Close();
    }
}
