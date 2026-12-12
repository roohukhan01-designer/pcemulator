using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace LiteEmu;

public partial class KeymapPage : UserControl
{
    public KeymapPage()
    {
        InitializeComponent();
        EnableBox.IsChecked = Config.Current.KeyMapEnabled;
        RefreshList();
    }

    void RefreshList()
    {
        KeyList.ItemsSource = null;
        KeyList.ItemsSource = Config.Current.Keys;
    }

    void Enable_Click(object sender, RoutedEventArgs e)
    {
        Config.Current.KeyMapEnabled = EnableBox.IsChecked == true;
        Config.Save();
    }

    void KeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        KeyBox.Text = k.ToString();
        e.Handled = true;
    }

    void Add_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(KeyBox.Text) ||
            !int.TryParse(XBox.Text, out var x) || !int.TryParse(YBox.Text, out var y) || x < 0 || y < 0 || x > 3840 || y > 2160)
        {
            MessageBox.Show("Press a key, then choose valid screen coordinates from the screenshot (X: 0–3840, Y: 0–2160).");
            return;
        }
        var name = KeyBox.Text;
        Config.Current.Keys.RemoveAll(k => k.Key == name);
        Config.Current.Keys.Add(new KeyBind { Key = name, X = x, Y = y });
        Config.Save();
        RefreshList();
    }

    void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (KeyList.SelectedItem is KeyBind kb)
        {
            Config.Current.Keys.Remove(kb);
            Config.Save();
            RefreshList();
        }
    }

    async void GetShot_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "") return;
        var tmp = Path.Combine(Path.GetTempPath(), "liteemu_pick.png");
        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        await Adb.Run($"-s {s} shell screencap -p /sdcard/liteemu_pick.png");
        await Adb.Run($"-s {s} pull /sdcard/liteemu_pick.png \"{tmp}\"");
        if (!File.Exists(tmp)) { Log.Write("Could not get screenshot."); return; }
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(tmp);
        bmp.EndInit();
        bmp.Freeze();
        Shot.Source = bmp;
        PickText.Text = $"Screen is {bmp.PixelWidth} x {bmp.PixelHeight}. Click on the picture to pick X and Y.";
    }

    void Shot_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Shot.Source is not BitmapSource b) return;
        var p = e.GetPosition(Shot);
        double pw = b.PixelWidth, ph = b.PixelHeight;
        double scale = Math.Min(Shot.ActualWidth / pw, Shot.ActualHeight / ph);
        if (scale <= 0) return;
        double ox = (Shot.ActualWidth - pw * scale) / 2;
        double oy = (Shot.ActualHeight - ph * scale) / 2;
        int x = (int)((p.X - ox) / scale);
        int y = (int)((p.Y - oy) / scale);
        if (x < 0 || y < 0 || x >= pw || y >= ph) return;
        XBox.Text = x.ToString();
        YBox.Text = y.ToString();
    }
}
