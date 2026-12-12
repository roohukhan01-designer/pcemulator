using System.Text.Json;

namespace LiteEmu;

/// <summary>Remembers app names and icons on disk so the Library loads instantly next time.</summary>
public static class AppMetaStore
{
    const long MaxApkBytes = 150L * 1024 * 1024;
    static string Dir => Path.Combine(Config.Dir, "appmeta");
    static string IndexPath => Path.Combine(Dir, "index.json");
    static Dictionary<string, string>? labels;

    static Dictionary<string, string> Labels()
    {
        if (labels != null) return labels;
        try { labels = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(IndexPath)) ?? new(); }
        catch { labels = new(); }
        return labels;
    }

    static void Save()
    {
        try { Directory.CreateDirectory(Dir); File.WriteAllText(IndexPath, JsonSerializer.Serialize(Labels())); } catch { }
    }

    public static bool Tried(string pkg) => Labels().ContainsKey(pkg);
    public static string? Label(string pkg) => Labels().TryGetValue(pkg, out var l) && l != "" ? l : null;
    public static string? IconPath(string pkg) { var p = Path.Combine(Dir, pkg + ".png"); return File.Exists(p) ? p : null; }

    /// <summary>Apps that failed before (too big, unreadable) get another chance.</summary>
    public static void ForgetFailures()
    {
        var d = Labels();
        foreach (var k in d.Where(x => x.Value == "" && IconPath(x.Key) == null).Select(x => x.Key).ToList()) d.Remove(k);
        Save();
    }

    /// <summary>Copies the APK off the device, reads its real name and icon, and caches them.</summary>
    public static async Task<bool> Fetch(string serial, string pkg)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "liteemu_" + pkg + ".apk");
        try
        {
            var o = await Adb.Run($"-s {serial} shell pm path {pkg}", 15000);
            var paths = o.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("package:")).Select(l => l.Substring(8)).ToList();
            var apk = paths.FirstOrDefault(p => p.EndsWith("base.apk")) ?? paths.FirstOrDefault();
            if (apk == null) return false;

            var sizeText = (await Adb.Run($"-s {serial} shell stat -c %s \"{apk}\"", 10000)).Trim();
            if (!long.TryParse(sizeText, out var size) || size > MaxApkBytes) { Labels()[pkg] = ""; Save(); return false; }

            await Adb.Run($"-s {serial} pull \"{apk}\" \"{tmp}\"", 180000);
            if (!File.Exists(tmp)) return false;

            var (label, icon) = await Task.Run(() => ApkInfo.Read(tmp));
            Directory.CreateDirectory(Dir);
            if (icon != null) await File.WriteAllBytesAsync(Path.Combine(Dir, pkg + ".png"), icon);
            Labels()[pkg] = label ?? "";
            Save();
            return label != null || icon != null;
        }
        catch (Exception ex) { Log.Write("App info failed for " + pkg + ": " + ex.Message); return false; }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }
}
