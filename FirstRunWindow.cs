using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LiteEmu;

/// <summary>
/// BlueStacks-style first-run screen. It runs the real downloads and installs (Provisioner)
/// but only shows an animated ring and one percentage. No file names, no technical steps.
/// </summary>
public sealed class FirstRunWindow : Window
{
    const double W = 828, H = 508;

    static readonly Dictionary<string, double> Weight = new()
    {
        ["adb"] = 3, ["qemu"] = 25, ["iso"] = 65, ["disk"] = 5, ["whpx"] = 2
    };

    static SolidColorBrush B(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;

    readonly List<ProvisionStep> steps = Provisioner.Plan();
    readonly bool toolsOnly;

    readonly System.Windows.Shapes.Path arc = new();
    readonly PathFigure figure = new();
    readonly ArcSegment seg = new();
    readonly TextBlock percentText = new(), title = new(), status = new(), hint = new();
    readonly StackPanel buttons = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };

    CancellationTokenSource? cts;
    double target, display, creepCap;
    string? runningId;
    double runningFrac = -1;
    bool closed, finished, failedState;
    string shownStatus = "", pendingStatus = "";

    /// <param name="toolsOnly">True when setup was done before and only ADB/QEMU need repairing.</param>
    public FirstRunWindow(bool toolsOnly = false)
    {
        this.toolsOnly = toolsOnly;
        if (toolsOnly) steps.RemoveAll(s => s.Id is "iso" or "disk");

        Title = "LiteEmu";
        Width = W + 32; Height = H + 32;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI");
        Content = BuildUi();

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        };
        timer.Tick += (_, _) => Tick();
        Loaded += async (_, _) => { timer.Start(); await RunSetup(); };
        Closing += (_, _) => { closed = true; timer.Stop(); cts?.Cancel(); };
    }

    // ---------------------------------------------------------------- UI
    UIElement BuildUi()
    {
        var root = new Border
        {
            Margin = new Thickness(16),
            CornerRadius = new CornerRadius(26),
            BorderBrush = B("#2B3A6B"),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromRgb(0x14, 0x1B, 0x3A), 0),
                new GradientStop(Color.FromRgb(0x0B, 0x0E, 0x17), 0.75),
                new GradientStop(Color.FromRgb(0x17, 0x10, 0x30), 1)
            }, new Point(0, 0), new Point(1, 1)),
            Effect = new DropShadowEffect { Color = Color.FromRgb(0x5B, 0x8C, 0xFF), BlurRadius = 34, ShadowDepth = 0, Opacity = 0.35 }
        };

        var layers = new Grid();
        layers.Children.Add(BuildParticles());
        layers.Children.Add(BuildCenter());
        layers.Children.Add(BuildCloseButton());
        root.Child = layers;
        return root;
    }

    UIElement BuildParticles()
    {
        var canvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        var rnd = new Random();
        for (int i = 0; i < 30; i++)
        {
            var size = rnd.NextDouble() * 3 + 1.5;
            var dot = new Ellipse
            {
                Width = size, Height = size,
                Fill = B("#8FB0FF"),
                Opacity = rnd.NextDouble() * 0.5 + 0.15
            };
            Canvas.SetLeft(dot, rnd.NextDouble() * W);
            Canvas.SetTop(dot, H + 10);
            var anim = new DoubleAnimation(H + 10, -20, TimeSpan.FromSeconds(9 + rnd.NextDouble() * 10))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(rnd.NextDouble() * 8)
            };
            dot.BeginAnimation(Canvas.TopProperty, anim);
            canvas.Children.Add(dot);
        }
        return canvas;
    }

    UIElement BuildCenter()
    {
        var ring = new Grid { Width = 240, Height = 240, HorizontalAlignment = HorizontalAlignment.Center };

        // slowly rotating dotted outer ring
        var outer = new Ellipse
        {
            Width = 236, Height = 236,
            Stroke = B("#3A4C8A"), StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 2, 6 },
            RenderTransformOrigin = new Point(0.5, 0.5)
        };
        var rot = new RotateTransform();
        outer.RenderTransform = rot;
        rot.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(16)) { RepeatBehavior = RepeatBehavior.Forever });
        ring.Children.Add(outer);

        // track
        ring.Children.Add(new Ellipse { Width = 200, Height = 200, Stroke = B("#1B2440"), StrokeThickness = 8 });

        // progress arc (centre 120,120 radius 100, starts at 12 o'clock)
        figure.StartPoint = new Point(120, 20);
        seg.Size = new Size(100, 100);
        seg.SweepDirection = SweepDirection.Clockwise;
        seg.Point = new Point(120, 20);
        figure.Segments.Add(seg);
        var geo = new PathGeometry();
        geo.Figures.Add(figure);
        arc.Data = geo;
        arc.StrokeThickness = 8;
        arc.StrokeStartLineCap = PenLineCap.Round;
        arc.StrokeEndLineCap = PenLineCap.Round;
        arc.Stroke = new LinearGradientBrush(Color.FromRgb(0x5B, 0x8C, 0xFF), Color.FromRgb(0xA0, 0x6B, 0xFF), 45);
        arc.Visibility = Visibility.Collapsed;
        var glow = new DropShadowEffect { Color = Color.FromRgb(0x6F, 0x8F, 0xFF), BlurRadius = 18, ShadowDepth = 0, Opacity = 0.6 };
        arc.Effect = glow;
        glow.BeginAnimation(DropShadowEffect.OpacityProperty,
            new DoubleAnimation(0.35, 1, TimeSpan.FromSeconds(1.4)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        var arcHost = new Canvas { Width = 240, Height = 240, IsHitTestVisible = false };
        arcHost.Children.Add(arc);
        ring.Children.Add(arcHost);

        // percentage
        percentText.Text = "0%";
        percentText.FontSize = 48;
        percentText.FontWeight = FontWeights.SemiBold;
        percentText.Foreground = B("#EAEDF5");
        percentText.HorizontalAlignment = HorizontalAlignment.Center;
        percentText.VerticalAlignment = VerticalAlignment.Center;
        ring.Children.Add(percentText);

        title.Text = "Setting up LiteEmu";
        title.FontSize = 26; title.FontWeight = FontWeights.Bold;
        title.Foreground = B("#EAEDF5");
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 22, 0, 0);

        status.Text = "Getting things ready…";
        shownStatus = pendingStatus = status.Text;
        status.FontSize = 14;
        status.Foreground = B("#8A93A8");
        status.HorizontalAlignment = HorizontalAlignment.Center;
        status.TextAlignment = TextAlignment.Center;
        status.Margin = new Thickness(0, 6, 0, 0);

        hint.FontSize = 11.5;
        hint.Foreground = B("#6F7A94");
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.Margin = new Thickness(0, 12, 0, 0);
        hint.MinHeight = 16;

        buttons.Orientation = Orientation.Horizontal;
        buttons.HorizontalAlignment = HorizontalAlignment.Center;
        buttons.Margin = new Thickness(0, 18, 0, 0);
        buttons.Visibility = Visibility.Collapsed;
        var again = new Button { Content = "Try again", MinWidth = 130, Padding = new Thickness(18, 10, 18, 10), Margin = new Thickness(0, 0, 10, 0) };
        if (Application.Current.TryFindResource("Accent") is Style accent) again.Style = accent;
        again.Click += async (_, _) =>
        {
            buttons.Visibility = Visibility.Collapsed;
            failedState = false;
            await RunSetup();
        };
        var anyway = new Button { Content = "Open anyway", MinWidth = 130, Padding = new Thickness(18, 10, 18, 10) };
        anyway.Click += (_, _) => Finish();
        buttons.Children.Add(again);
        buttons.Children.Add(anyway);

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(ring);
        stack.Children.Add(title);
        stack.Children.Add(status);
        stack.Children.Add(hint);
        stack.Children.Add(buttons);
        return stack;
    }

    UIElement BuildCloseButton()
    {
        var x = new TextBlock
        {
            Text = "✕", FontSize = 14, Foreground = B("#8A93A8"),
            Padding = new Thickness(14, 10, 14, 10), Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 6, 8, 0)
        };
        x.MouseEnter += (_, _) => x.Foreground = Brushes.White;
        x.MouseLeave += (_, _) => x.Foreground = B("#8A93A8");
        x.MouseLeftButtonUp += (_, _) => Close();
        return x;
    }

    // ---------------------------------------------------------------- progress
    static double W_(string id) => Weight.TryGetValue(id, out var w) ? w : 1;

    void Recalc(ProvisionStep s, double f)
    {
        double total = steps.Sum(x => W_(x.Id));
        double done = steps.Where(x => x.State is StepState.Done or StepState.Skipped or StepState.Failed).Sum(x => W_(x.Id));
        bool running = s.State == StepState.Running;
        runningId = running ? s.Id : null;
        runningFrac = f;
        double partial = running ? W_(s.Id) * Math.Clamp(f, 0, 1) : 0;
        creepCap = running ? (done + 0.9 * W_(s.Id)) / total * 100 : 100;
        target = Math.Max(target, (done + partial) / total * 100);
    }

    void OnProgress(ProvisionStep s, double f, string text)
    {
        if (closed) return;
        Recalc(s, f);
        hint.Text = (text ?? "").Contains("permission", StringComparison.OrdinalIgnoreCase)
            ? "If Windows asks for permission, choose Yes."
            : "";
    }

    static string StatusFor(double p) =>
        p < 8 ? "Getting things ready…" :
        p < 35 ? "Setting up your gaming engine…" :
        p < 85 ? "Preparing your Android environment…" :
        p < 100 ? "Almost there…" : "All set!";

    void Tick()
    {
        // steps with unknown length still creep forward so the screen never looks frozen
        if (runningId != null && runningFrac < 0 && target < creepCap)
            target = Math.Min(creepCap, target + 0.04);

        var t = Math.Min(target, finished ? 100 : 99);
        if (display < t) display = Math.Min(t, display + Math.Max(0.05, (t - display) * 0.08));

        percentText.Text = $"{(int)Math.Floor(display + 0.001)}%";
        UpdateArc(display);
        if (!failedState) SetStatus(StatusFor(display));
    }

    void UpdateArc(double percent)
    {
        if (percent < 0.4) { arc.Visibility = Visibility.Collapsed; return; }
        arc.Visibility = Visibility.Visible;
        var deg = Math.Min(percent, 99.99) / 100.0 * 360.0;
        var rad = deg * Math.PI / 180.0;
        seg.Point = new Point(120 + 100 * Math.Sin(rad), 120 - 100 * Math.Cos(rad));
        seg.IsLargeArc = deg > 180;
    }

    void SetStatus(string text)
    {
        if (text == shownStatus) return;
        shownStatus = text;
        pendingStatus = text;
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) =>
        {
            if (failedState) return;
            status.Text = pendingStatus;
            status.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        };
        status.BeginAnimation(OpacityProperty, fade);
    }

    // ---------------------------------------------------------------- run
    async Task RunSetup()
    {
        foreach (var s in steps) { s.State = StepState.Waiting; s.Note = ""; }
        title.Text = "Setting up LiteEmu";
        hint.Text = "";
        finished = false;

        cts = new CancellationTokenSource();
        bool cancelled = false;
        try { await Provisioner.RunAsync(steps, OnProgress, cts.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        catch (Exception ex) { Log.Write("First-run setup error: " + ex.Message); }

        if (closed || cancelled) return;

        if (steps.Any(s => s.State == StepState.Failed))
        {
            ShowFailure();
            return;
        }

        finished = true;
        target = 100;
        while (display < 99.9 && !closed) await Task.Delay(50);
        if (closed) return;
        title.Text = "You're all set";
        hint.Text = "";
        await Task.Delay(900);
        if (!closed) Finish();
    }

    void ShowFailure()
    {
        failedState = true;
        title.Text = "Setup couldn't finish";
        status.BeginAnimation(OpacityProperty, null);
        status.Opacity = 1;
        status.Text = "Please check your internet connection and try again.";
        hint.Text = "";
        buttons.Visibility = Visibility.Visible;
    }

    void Finish()
    {
        Tools.AutoDetect();
        if (!toolsOnly) Config.Current.SetupCompleted = Provisioner.IsReady();
        Config.Save();
        try { DialogResult = true; } catch (InvalidOperationException) { }
        if (!closed) Close();
    }
}
