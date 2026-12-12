using System.ComponentModel;
using System.Windows;
using System.IO;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace LiteEmu;

public partial class MainWindow : Window
{
    readonly Dictionary<string, UserControl> pages = new();
    bool closingDone;
    bool fullScreen;

    public MainWindow()
    {
        InitializeComponent();
        Log.Line += s => Dispatcher.InvokeAsync(() =>
        {
            LogBox.AppendText(s + "\n");
            LogBox.ScrollToEnd();
        });
        Config.Load();
        Tools.AutoDetect();
        Closing += MainWindow_Closing;
        Go("home");
        RefreshEngine();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        t.Tick += (_, _) => RefreshEngine();
        t.Start();
        Log.Write("LiteEmu is ready.");
        foreach (var p in Tools.Problems()) Log.Write("! " + p);
    }

    static readonly Brush Ok = new SolidColorBrush(Color.FromRgb(61, 220, 151));
    static readonly Brush No = new SolidColorBrush(Color.FromRgb(255, 107, 122));
    static readonly Brush Wait = new SolidColorBrush(Color.FromRgb(251, 191, 36));

    void RefreshEngine()
    {
        var c = Config.Current;
        bool q = File.Exists(c.QemuPath), a = File.Exists(c.AdbPath);
        bool img = File.Exists(c.IsoPath) || c.Instances.Any(i => File.Exists(i.DiskPath));
        DotQemu.Fill = q ? Ok : No; DotAdb.Fill = a ? Ok : No; DotImg.Fill = img ? Ok : No;
        var ready = q && a && img;
        EngineDot.Fill = ready ? Ok : Wait;
        EngineText.Text = ready ? "Ready" : "Setup needed";
    }

    void Setup_Click(object sender, RoutedEventArgs e)
    {
        new FirstRunWindow { Owner = this }.ShowDialog();
        RefreshEngine();
    }

    void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.F11) return;
        fullScreen = !fullScreen;
        WindowStyle = fullScreen ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = fullScreen ? WindowState.Maximized : WindowState.Normal;
        e.Handled = true;
    }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (Host == null) return;
        if (sender is RadioButton rb && rb.Tag is string key) Go(key);
    }

    void Go(string key)
    {
        if (!pages.TryGetValue(key, out var page))
        {
            switch (key)
            {
                case "home": page = new HomePage(); break;
                case "library": page = new LibraryPage(); break;
                case "emulator": page = new EmulatorPage(); break;
                case "apps": page = new AppsPage(); break;
                case "keys": page = new KeymapPage(); break;
                case "perf": page = new PerfPage(); break;
                case "about": page = new AboutPage(); break;
                default: page = new SettingsPage(); break;
            }
            pages[key] = page;
        }
        Host.Content = page;
        PageTitle.Text = key switch
        {
            "home" => "Instances", "library" => "Library", "emulator" => "Android screen", "apps" => "Apps and ADB",
            "keys" => "Key mapping", "perf" => "Performance", "about" => "About", _ => "Settings"
        };
    }

    async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (closingDone || Vm.Running.Count == 0) return;
        e.Cancel = true;
        var r = MessageBox.Show("An emulator is still running.\nStop it and close LiteEmu?",
            "LiteEmu", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        await Vm.StopAll();
        closingDone = true;
        Close();
    }
}
