using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace LiteEmu;

public partial class AppsPage : UserControl
{
    List<(string Serial, string State)> devs = new();
    List<string> allPkgs = new();

    public AppsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await RefreshDevices();
    }

    async Task RefreshDevices()
    {
        devs = await Adb.Devices();
        DevList.ItemsSource = devs.Select(d => d.Serial + "    [" + d.State + "]").ToList();

        // Never auto-select an offline transport: it cannot install APKs or run shell commands.
        var idx = devs.FindIndex(d => d.Serial == Adb.Serial && d.State == "device");
        if (idx < 0) idx = devs.FindIndex(d => d.State == "device");
        if (idx >= 0)
        {
            DevList.SelectedIndex = idx;
            Adb.Serial = devs[idx].Serial;
        }
        else
        {
            Adb.Serial = "";
            allPkgs.Clear();
            ApplyFilter();
            if (devs.Any(d => d.State == "offline"))
                Log.Write("ADB sees the emulator but it is OFFLINE. Android's adbd service is not ready; APK installation is unavailable until the device state becomes [device].");
        }
    }

    void Dev_Changed(object sender, SelectionChangedEventArgs e)
    {
        var i = DevList.SelectedIndex;
        if (i >= 0 && i < devs.Count)
            Adb.Serial = devs[i].State == "device" ? devs[i].Serial : "";
    }

    async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshDevices();
        await LoadApps();
    }

    async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (Vm.Running.Count == 0) { Log.Write("No emulator is running."); return; }
        foreach (var rv in Vm.Running.Values.ToList())
            Log.Write("ADB " + rv.Inst.Name + ": " + await Adb.ConnectVm(rv.Inst, 30000));
        await RefreshDevices();
    }

    async void ConnectIp_Click(object sender, RoutedEventArgs e)
    {
        Log.Write(await Adb.Run("connect " + IpBox.Text.Trim(), 10000));
        await RefreshDevices();
    }

    async void Disc_Click(object sender, RoutedEventArgs e)
    {
        Log.Write(await Adb.Run("disconnect", 10000));
        Adb.Serial = "";
        await RefreshDevices();
    }

    async void Key_Click(object sender, RoutedEventArgs e)
    {
        var s = await Adb.OnlineSerial();
        if (s == "" || sender is not Button b) return;
        Log.Write(await Adb.Run($"-s {s} shell input keyevent {b.Tag}", 10000));
    }

    async void Shot_Click(object sender, RoutedEventArgs e)
    {
        var s = await Adb.OnlineSerial();
        if (s == "") return;
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "LiteEmu");
        Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
        await Adb.Run($"-s {s} shell screencap -p /sdcard/liteemu.png");
        await Adb.Run($"-s {s} pull /sdcard/liteemu.png \"{f}\"");
        if (File.Exists(f))
        {
            Log.Write("Screenshot saved: " + f);
            try { Process.Start("explorer.exe", $"/select,\"{f}\""); } catch { }
        }
        else Log.Write("Screenshot failed.");
    }

    async void Push_Click(object sender, RoutedEventArgs e)
    {
        var s = await Adb.OnlineSerial();
        if (s == "") return;
        var d = new OpenFileDialog { Multiselect = true };
        if (d.ShowDialog() != true) return;
        foreach (var f in d.FileNames)
        {
            Log.Write("Sending " + Path.GetFileName(f) + " ...");
            Log.Write(await Adb.Run($"-s {s} push \"{f}\" /sdcard/Download/", 300000));
        }
    }

    async void Reboot_Click(object sender, RoutedEventArgs e)
    {
        var s = await Adb.OnlineSerial();
        if (s == "") return;
        Log.Write("Rebooting Android...");
        Log.Write(await Adb.Run($"-s {s} reboot", 10000));
    }

    async void Shell_Click(object sender, RoutedEventArgs e) => await RunShell();

    async void Shell_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await RunShell();
    }

    async Task RunShell()
    {
        var s = await Adb.OnlineSerial();
        if (s == "" || string.IsNullOrWhiteSpace(ShellBox.Text)) return;
        Log.Write("$ " + ShellBox.Text);
        Log.Write(await Adb.Run($"-s {s} shell {ShellBox.Text}", 30000));
    }

    // ----- APK install -----
    async Task InstallFiles(IEnumerable<string> files)
    {
        var selectedFiles = files.Where(f => f.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)).ToList();
        if (selectedFiles.Count == 0) { Log.Write("Choose one or more .apk files."); return; }

        var s = await Adb.OnlineSerial();
        if (s == "")
        {
            Log.Write("APK NOT installed: the emulator is ADB [offline]. Wait until Apps > Devices shows 127.0.0.1:PORT [device], then retry. This is a connection problem, not an APK-file problem.");
            return;
        }

        foreach (var f in selectedFiles)
        {
            var name = Path.GetFileName(f);
            Log.Write("Installing " + name + " ...");
            var o = await Adb.Run($"-s {s} install -r \"{f}\"", 300000);
            if (o.Contains("Success", StringComparison.OrdinalIgnoreCase))
                Log.Write("✔ Installed " + name);
            else
                Log.Write("✖ APK install failed for " + name + ": " + o);
        }
        await LoadApps();
    }

    async void Install_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "APK files|*.apk", Multiselect = true };
        if (d.ShowDialog() == true) await InstallFiles(d.FileNames);
    }

    async void Page_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await InstallFiles(files);
    }

    // ----- installed apps -----
    async Task LoadApps()
    {
        var s = await Adb.OnlineSerial();
        if (s == "") return;
        var o = await Adb.Run($"-s {s} shell pm list packages -3", 20000);
        if (o.StartsWith("Error:", StringComparison.OrdinalIgnoreCase) ||
            o.Contains("offline", StringComparison.OrdinalIgnoreCase))
        {
            Log.Write("Could not list installed apps: " + o);
            return;
        }
        allPkgs = o.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("package:"))
            .Select(l => l.Substring(8))
            .OrderBy(x => x)
            .ToList();
        ApplyFilter();
    }

    void ApplyFilter()
    {
        if (AppList == null || FilterBox == null) return;
        var f = FilterBox.Text.Trim().ToLowerInvariant();
        AppList.ItemsSource = allPkgs.Where(p => f == "" || p.ToLowerInvariant().Contains(f)).ToList();
    }

    void Filter_Changed(object sender, TextChangedEventArgs e) => ApplyFilter();
    async void LoadApps_Click(object sender, RoutedEventArgs e) => await LoadApps();

    string? Pkg()
    {
        if (AppList.SelectedItem is string p) return p;
        Log.Write("Select an app in the list first.");
        return null;
    }

    async void Launch_Click(object sender, RoutedEventArgs e)
    {
        var s = await Adb.OnlineSerial(); var p = Pkg();
        if (s == "" || p == null) return;
        Log.Write(await Adb.Run($"-s {s} shell monkey -p {p} -c android.intent.category.LAUNCHER 1", 15000));
    }

    async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var s = await Adb.OnlineSerial(); var p = Pkg();
        if (s == "" || p == null) return;
        Log.Write(await Adb.Run($"-s {s} shell pm clear {p}", 15000));
    }

    async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var s = await Adb.OnlineSerial(); var p = Pkg();
        if (s == "" || p == null) return;
        if (MessageBox.Show("Uninstall " + p + "?", "Uninstall", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Log.Write(await Adb.Run($"-s {s} uninstall {p}", 60000));
        await LoadApps();
    }
}
