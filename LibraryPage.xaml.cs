using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace LiteEmu;

public sealed class AppTile : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    void Changed(params string[] names) { foreach (var n in names) PropertyChanged?.Invoke(this, new(n)); }

    string name = "";
    System.Windows.Media.ImageSource? icon;
    public string Package { get; init; } = "";
    public string Letter { get; private set; } = "?";
    public Brush Brush { get; init; } = Brushes.Gray;

    public string Name
    {
        get => name;
        set { name = value; Letter = value.Length > 0 ? value.Substring(0, 1).ToUpperInvariant() : "?"; Changed(nameof(Name), nameof(Letter)); }
    }
    public System.Windows.Media.ImageSource? Icon
    {
        get => icon;
        set { icon = value; Changed(nameof(Icon), nameof(IconVisibility), nameof(LetterVisibility)); }
    }
    public Visibility IconVisibility => icon != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LetterVisibility => icon != null ? Visibility.Collapsed : Visibility.Visible;
}

public partial class LibraryPage : UserControl
{
    static readonly (string a, string b)[] Palette =
    {
        ("#6A9BFF", "#7C5CFF"), ("#FF7A7A", "#FF4D8D"), ("#34D399", "#0EA5A4"), ("#FBBF24", "#F97316"),
        ("#60A5FA", "#06B6D4"), ("#A78BFA", "#EC4899"), ("#4ADE80", "#65A30D"), ("#F472B6", "#8B5CF6"),
    };
    static readonly HashSet<string> Generic = new() { "android", "app", "apps", "mobile", "game", "games", "gp", "release", "prod", "google", "main", "client", "free" };

    List<AppTile> all = new();

    public LibraryPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Load();
        Unloaded += (_, _) => loadId++;
        Show();
    }

    static string Pretty(string pkg)
    {
        var parts = pkg.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var pick = parts.LastOrDefault(p => !Generic.Contains(p.ToLowerInvariant())) ?? parts.LastOrDefault() ?? pkg;
        pick = pick.Replace('_', ' ');
        return pick.Length == 0 ? pkg : char.ToUpperInvariant(pick[0]) + pick.Substring(1);
    }

    static void ApplyIcon(AppTile t)
    {
        var p = AppMetaStore.IconPath(t.Package);
        if (p == null) return;
        try
        {
            var bi = new System.Windows.Media.Imaging.BitmapImage();
            bi.BeginInit();
            bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bi.UriSource = new Uri(p);
            bi.DecodePixelWidth = 272;
            bi.EndInit();
            bi.Freeze();
            t.Icon = bi;
        }
        catch { }
    }

    int loadId;

    async Task FetchMissing(string serial, int id)
    {
        var todo = all.Where(t => !AppMetaStore.Tried(t.Package)).ToList();
        int n = 0;
        foreach (var t in todo)
        {
            if (id != loadId) return;
            SubText.Text = $"Loading app names and icons…  {++n} of {todo.Count}";
            await AppMetaStore.Fetch(serial, t.Package);
            if (id != loadId) return;
            var l = AppMetaStore.Label(t.Package);
            if (l != null) t.Name = l;
            ApplyIcon(t);
        }
        if (id == loadId) SubText.Text = "Your installed games and apps. Click a tile to play.";
    }

    static AppTile Make(string pkg)
    {
        var name = Pretty(pkg);
        var h = 0; foreach (var c in pkg) h = unchecked(h * 31 + c);
        var (a, b) = Palette[(h & 0x7fffffff) % Palette.Length];
        var br = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a), (Color)ColorConverter.ConvertFromString(b), 45);
        var tile = new AppTile { Package = pkg, Name = AppMetaStore.Label(pkg) ?? name, Brush = br };
        ApplyIcon(tile);
        return tile;
    }

    async Task Load()
    {
        var s = Adb.CurrentSerial();
        if (s == "") { all = new(); loadId++; Show(); return; }
        var o = await Adb.Run($"-s {s} shell pm list packages -3", 20000);
        all = o.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("package:"))
               .Select(l => l.Substring(8)).OrderBy(p => Pretty(p)).Select(Make).ToList();
        Show();
        var id = ++loadId;
        await FetchMissing(s, id);
    }

    void Show()
    {
        if (Tiles == null || SearchBox == null) return;
        var f = SearchBox.Text.Trim().ToLowerInvariant();
        var list = all.Where(t => f == "" || t.Name.ToLowerInvariant().Contains(f) || t.Package.ToLowerInvariant().Contains(f)).ToList();
        Tiles.ItemsSource = list;
        EmptyBox.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (list.Count == 0)
        {
            var hasDevice = Adb.CurrentSerial() != "";
            EmptyText.Text = all.Count > 0 ? "No matches" : hasDevice ? "No apps installed yet" : "No device connected";
            EmptySub.Text = all.Count > 0 ? "Try a different search."
                : hasDevice ? "Press “Add APK” or drop .apk files here."
                : "Start an instance on the Instances page, then press Refresh.";
        }
    }

    void Search_Changed(object sender, TextChangedEventArgs e) => Show();
    async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        AppMetaStore.ForgetFailures();
        await Load();
    }

    async void Tile_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "" || (sender as Button)?.Tag is not string p) return;
        Log.Write("Launching " + Pretty(p) + " …");
        await Adb.Run($"-s {s} shell monkey -p {p} -c android.intent.category.LAUNCHER 1", 15000);
    }

    async Task Install(IEnumerable<string> files)
    {
        var s = Adb.Need();
        if (s == "") return;
        foreach (var f in files.Where(f => f.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)))
        {
            var name = Path.GetFileName(f);
            Log.Write("Installing " + name + " ...");
            var o = await Adb.Run($"-s {s} install -r \"{f}\"", 300000);
            Log.Write(o.Contains("Success") ? "✔ Installed " + name : "✖ " + o);
        }
        await Load();
    }

    async void Add_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "APK files|*.apk", Multiselect = true };
        if (d.ShowDialog() == true) await Install(d.FileNames);
    }

    async void Page_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await Install(files);
    }
}
