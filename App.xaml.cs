using System.Windows;

namespace LiteEmu;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Config.Load();
        Tools.AutoDetect();
        // First run: full automatic setup. Later runs: silently repair ADB/QEMU only if they went missing.
        if (!Config.Current.SetupCompleted)
            new FirstRunWindow().ShowDialog();
        else if (!Provisioner.ToolsReady())
            new FirstRunWindow(toolsOnly: true).ShowDialog();

        var splash = new SplashWindow();
        splash.Show();

        var main = new MainWindow();
        MainWindow = main;
        main.Loaded += (_, _) =>
        {
            if (splash.IsVisible) splash.Close();
            main.Activate();
        };
        main.Show();
    }

    public App()
    {
        DispatcherUnhandledException += (s, e) =>
        {
            Log.Write("Error: " + e.Exception);
            MessageBox.Show("LiteEmu encountered an error:\n\n" + e.Exception.Message,
                "LiteEmu", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
    }
}
