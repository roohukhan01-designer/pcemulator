using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace LiteEmu;

public partial class AboutPage : UserControl
{
    const string Email = "rk.roohukhan@gmail.com";

    public AboutPage()
    {
        InitializeComponent();
        var v = typeof(AboutPage).Assembly.GetName().Version;
        var text = v == null ? "1.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        VersionChip.Text = "Version " + text;
        VersionText.Text = text;
        DataText.Text = Config.Dir;
    }

    void Mail_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("mailto:" + Email + "?subject=LiteEmu%20support") { UseShellExecute = true }); }
        catch { CopyNote.Text = "No email app found. Address: " + Email; }
    }

    void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Email); CopyNote.Text = "Address copied."; }
        catch { CopyNote.Text = "Could not copy. Address: " + Email; }
    }

    void Folder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Config.Dir);
        Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.Dir + "\"") { UseShellExecute = true });
    }
}
