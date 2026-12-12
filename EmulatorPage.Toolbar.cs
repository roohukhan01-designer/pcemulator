using System.Windows;
using System.Windows.Controls;

namespace LiteEmu;

// Side toolbar: Back, Home, Recents, volume, rotate, screenshot, screen recording.
public partial class EmulatorPage
{
    Task<string>? recording;
    string recSerial = "";

    static string Folder(Environment.SpecialFolder f)
    {
        var d = Path.Combine(Environment.GetFolderPath(f), "LiteEmu");
        Directory.CreateDirectory(d);
        return d;
    }

    async void Key_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "" || (sender as Button)?.Tag is not string code) return;
        await Adb.Run($"-s {s} shell input keyevent {code}", 10000);
    }

    async void Rotate_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "") return;
        var cur = (await Adb.Run($"-s {s} shell settings get system user_rotation", 8000)).Trim();
        var next = cur == "0" ? 1 : 0;
        await Adb.Run($"-s {s} shell settings put system accelerometer_rotation 0", 8000);
        await Adb.Run($"-s {s} shell settings put system user_rotation {next}", 8000);
    }

    async void Shot_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "") return;
        var file = Path.Combine(Folder(Environment.SpecialFolder.MyPictures), $"LiteEmu-{DateTime.Now:yyyyMMdd-HHmmss}.png");
        await Adb.Run($"-s {s} shell screencap -p /sdcard/liteemu_shot.png", 20000);
        await Adb.Run($"-s {s} pull /sdcard/liteemu_shot.png \"{file}\"", 30000);
        await Adb.Run($"-s {s} shell rm /sdcard/liteemu_shot.png", 8000);
        Log.Write(File.Exists(file) ? "📷 Screenshot saved: " + file : "✖ Screenshot failed.");
        if (File.Exists(file)) StatusText.Text = "Screenshot saved to Pictures\\LiteEmu";
    }

    async void Rec_Click(object sender, RoutedEventArgs e)
    {
        if (recording == null)
        {
            var s = Adb.Need();
            if (s == "") return;
            recSerial = s;
            recording = Adb.Run($"-s {s} shell screenrecord --time-limit 180 /sdcard/liteemu_rec.mp4", 200000);
            RecBtn.Content = "⏹";
            StatusText.Text = "Recording… press ⏹ to stop";
            return;
        }

        var s2 = recSerial;
        await Adb.Run($"-s {s2} shell pkill -2 screenrecord", 8000);
        try { await recording; } catch { }
        recording = null;
        RecBtn.Content = "⏺";
        var file = Path.Combine(Folder(Environment.SpecialFolder.MyVideos), $"LiteEmu-{DateTime.Now:yyyyMMdd-HHmmss}.mp4");
        await Task.Delay(800);
        await Adb.Run($"-s {s2} pull /sdcard/liteemu_rec.mp4 \"{file}\"", 120000);
        await Adb.Run($"-s {s2} shell rm /sdcard/liteemu_rec.mp4", 8000);
        Log.Write(File.Exists(file) ? "🎥 Recording saved: " + file : "✖ Recording failed. This Android image may not support screen recording.");
        if (File.Exists(file)) StatusText.Text = "Recording saved to Videos\\LiteEmu";
    }
}
