using System.Diagnostics;

// An owned tool window stays accessible even when the mirror is fullscreen.
sealed class LiveSettingsForm : Form
{
    private const int TransitionStepMs = LiveSettings.TransitionStepMs;
    private readonly RangeTrackBar brightness, color, smoothing, lookahead, resolution, targetFps, transition, feather;
    private readonly CheckBox blending, scrolling, pulses, adaptive, bezier;
    private readonly Label summary, feedback, rate, lookaheadHint;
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
        ClientSize = new Size(360, 638);
        BackColor = Color.FromArgb(25, 30, 36);
        ForeColor = Color.FromArgb(211, 221, 231);

        summary = Caption("", 18, 8, 178);
        rate = Caption("No frames yet", 196, 8, 146);
        rate.TextAlign = ContentAlignment.MiddleRight;
        brightness = Slider("Brightness", 34, 1, 100, value => $"{value}%");
        color = Slider("Color", 84, 0, 100, value => $"{value}%");
        smoothing = Slider("Smoothing radius", 134, 0, LiveSettings.MaxSteps,
            value => value == 0 ? "Off" : $"{Duration(value)} per side");
        lookahead = Slider("Pulse lookahead", 184, 0, LiveSettings.MaxSteps, Duration);
        lookahead.MarkRange(0, LiveSettings.RecommendedLookaheadSteps, Color.FromArgb(224, 90, 97));
        lookaheadHint = Caption("", 18, 234, 324);
        lookaheadHint.Name = "LookaheadHint";
        blending = new CheckBox
        {
            Name = "AdaptiveBlending", Text = "Adaptive blending",
            AccessibleDescription = "Reduces smoothing for small changes. Requires a nonzero smoothing radius.",
            Bounds = new Rectangle(18, 258, 168, 26)
        };
        Controls.Add(blending);
        scrolling = new CheckBox
        {
            Name = "FollowScrolling", Text = "Follow scrolling",
            AccessibleDescription = "Reduces damping where details move together. Requires adaptive blending.",
            Bounds = new Rectangle(192, 258, 150, 26)
        };
        Controls.Add(scrolling);
        pulses = new CheckBox
        {
            Name = "PulseCorrection", Text = "Pulse correction",
            AccessibleDescription = "Slow confirmed brightness pulses. Requires lookahead.",
            Bounds = new Rectangle(18, 284, 168, 26)
        };
        Controls.Add(pulses);
        Caption($"Pulses up to {PulseMap.MaxPulseMs} ms", 192, 286, 150).ForeColor = Color.FromArgb(164, 183, 197);
        resolution = Slider("Processing resolution", 312, 0, LiveSettings.Limits.Length - 1,
            index => LiveSettings.Limits[index] == 0 ? "Native" : $"{LiveSettings.Limits[index]} px max");
        targetFps = Slider("Target FPS", 362, LiveSettings.MinFps, LiveSettings.MaxFps, value => $"{value} fps");

        adaptive = new CheckBox
        {
            Name = "AdaptiveDamping", Text = "Adaptive grid damping",
            Bounds = new Rectangle(18, 412, 168, 26)
        };
        Controls.Add(adaptive);
        bezier = new CheckBox
        {
            Name = "BezierFeather", Text = "Bézier feathering",
            Bounds = new Rectangle(192, 412, 150, 26)
        };
        Controls.Add(bezier);
        transition = Slider("Grid transition", 438, LiveSettings.MinTransitionMs / TransitionStepMs,
            LiveSettings.MaxTransitionMs / TransitionStepMs,
            value => $"{value * TransitionStepMs} ms full scale");
        transition.AccessibleDescription = "Time to cross the full brightness range at the target FPS. Shorter times weaken grid damping.";
        feather = Slider("Feather width", 488, 0, LiveSettings.MaxFeather,
            value => value == 0 ? "Off" : $"{value} px");
        feedback = Caption("", 18, 538, 324);
        feedback.Name = "TimingFeedback";
        feedback.Height = 42;
        feedback.ForeColor = Color.FromArgb(164, 183, 197);
        Button defaults = Command("Defaults", 18, 114, Color.FromArgb(51, 61, 72));
        defaults.Click += (_, _) => SetValues(new LiveSettings());
        Button save = Command("Apply and save", 182, 160, Color.FromArgb(34, 101, 100));
        save.Click += (_, _) => Save();
        AcceptButton = save;

        brightness.ValueChanged += LimitColor;
        color.ValueChanged += LimitColor;
        blending.CheckedChanged += (_, _) => ShowChanges();
        scrolling.CheckedChanged += (_, _) => ShowChanges();
        pulses.CheckedChanged += (_, _) => ShowChanges();
        adaptive.CheckedChanged += (_, _) => ShowChanges();
        foreach (TrackBar slider in new[] { brightness, color, smoothing, lookahead, resolution, targetFps, transition, feather })
            slider.ValueChanged += (_, _) => ShowChanges();
        SetValues(current);
        ResumeLayout(true);
    }

    private static string Duration(int steps) => steps == 0 ? "Off" : $"{steps * LiveSettings.StepMs} ms";

    private void LimitColor(object? sender, EventArgs e)
    {
        // Keep the 0–100 scale fixed so a given percentage always has the same position.
        if (color.Value > brightness.Value)
            color.Value = brightness.Value;
    }

    private Label Caption(string text, int x, int y, int width)
    {
        Label label = new() { Text = text, Bounds = new Rectangle(x, y, width, 22),
            TextAlign = ContentAlignment.MiddleLeft };
        Controls.Add(label);
        return label;
    }

    private RangeTrackBar Slider(string name, int top, int minimum, int maximum, Func<int, string> format)
    {
        Caption(name, 18, top, 200);
        Label value = Caption("", 220, top, 122);
        value.ForeColor = Color.FromArgb(115, 215, 200);
        value.TextAlign = ContentAlignment.MiddleRight;
        RangeTrackBar slider = new()
        {
            Name = name, AccessibleName = name, Minimum = minimum, Maximum = maximum,
            TickStyle = TickStyle.None, AutoSize = false, Bounds = new Rectangle(0, top + 22, 360, 28),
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
            Bounds = new Rectangle(left, 586, width, 36) };
        button.FlatAppearance.BorderSize = 0;
        Controls.Add(button);
        return button;
    }

    private void SetValues(LiveSettings settings)
    {
        brightness.Value = settings.Brightness;
        color.Value = settings.Color;
        smoothing.Value = settings.SmoothingSteps;
        lookahead.Value = settings.LookaheadSteps;
        blending.Checked = settings.AdaptiveBlending;
        scrolling.Checked = settings.FollowScrolling;
        pulses.Checked = settings.PulseCorrection;
        resolution.Value = Array.IndexOf(LiveSettings.Limits, settings.MaxEdge);
        targetFps.Value = settings.TargetFps;
        adaptive.Checked = settings.AdaptiveDamping;
        transition.Value = settings.TransitionMs / TransitionStepMs;
        feather.Value = settings.FeatherPixels;
        bezier.Checked = settings.BezierFeather;
        ShowChanges();
    }

    private LiveSettings Values() => new()
    {
        Brightness = brightness.Value, Color = color.Value, SmoothingSteps = smoothing.Value,
        LookaheadSteps = lookahead.Value, AdaptiveBlending = blending.Checked, FollowScrolling = scrolling.Checked,
        PulseCorrection = pulses.Checked, TransitionMs = transition.Value * TransitionStepMs,
        MaxEdge = LiveSettings.Limits[resolution.Value], TargetFps = targetFps.Value,
        AdaptiveDamping = adaptive.Checked, FeatherPixels = feather.Value, BezierFeather = bezier.Checked
    };

    private void ShowChanges()
    {
        UpdateSummary();
        LiveSettings preview = Values();
        color.MarkRange(brightness.Value, color.Maximum, Color.FromArgb(57, 62, 69));
        color.AccessibleDescription = $"Limited by brightness to {brightness.Value}%.";
        bool shortWindow = lookahead.Value < LiveSettings.RecommendedLookaheadSteps;
        string recommended = Duration(LiveSettings.RecommendedLookaheadSteps);
        lookaheadHint.ForeColor = shortWindow ? Color.FromArgb(255, 139, 143) : feedback.ForeColor;
        lookaheadHint.Text = shortWindow
            ? $"Short lookahead. {recommended} recommended."
            : $"{recommended} recommended. {preview.LookaheadFrames()} future frames selected.";
        lookahead.AccessibleDescription = lookaheadHint.Text;
        blending.Enabled = smoothing.Value > 0;
        scrolling.Enabled = preview.UsesAdaptiveBlending();
        pulses.Enabled = lookahead.Value > 0;
        transition.Enabled = preview.AdaptiveDamping;
        feather.Enabled = preview.AdaptiveDamping && preview.DampingStep() > 1;
        bezier.Enabled = feather.Enabled && preview.FeatherPixels > 0;
        feedback.Text = Timing(preview);
        if (transition.Enabled)
            feedback.Text += feather.Enabled
                ? "\nShorter grid transitions weaken damping."
                : "\nShorter times weaken damping. Feathering inactive.";
        else if (!blending.Enabled)
            feedback.Text += "\nAdaptive blending needs smoothing.";
        else if (scrolling.Enabled && scrolling.Checked)
            feedback.Text += "\nLess damping on matched scrolling details.";
        else if (preview.UsesAdaptiveBlending())
            feedback.Text += "\nSmall changes get less smoothing.";
        else
            feedback.Text += $"\nColor limit {brightness.Value}%.";
    }

    private static string Timing(LiveSettings settings)
    {
        int samples = 2 * settings.SmoothingFrames() + 1;
        string blend = samples == 1 ? "1 frame (no blend)" : $"{samples} blended frames";
        return $"Picture delay ~{settings.NominalDelayMs()} ms  ·  {blend}";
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
            LiveSettings settings = Values();
            apply(settings);
            feedback.Text = Timing(settings) + "\nSaved for future live sessions.";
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
