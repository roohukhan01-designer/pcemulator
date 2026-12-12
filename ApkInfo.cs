using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace LiteEmu;

/// <summary>Reads an app's real name and icon straight from its APK (binary manifest + resources.arsc).</summary>
public static class ApkInfo
{
    static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
    static uint U32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));

    sealed class Pool
    {
        readonly string[] items;
        public Pool(byte[] b, int off)
        {
            int count = (int)U32(b, off + 8);
            uint flags = U32(b, off + 16);
            int strStart = (int)U32(b, off + 20);
            int hdr = U16(b, off + 2);
            bool utf8 = (flags & 0x100) != 0;
            items = new string[count];
            for (int i = 0; i < count; i++)
            {
                int p = off + strStart + (int)U32(b, off + hdr + i * 4);
                try { items[i] = utf8 ? Utf8(b, p) : Utf16(b, p); } catch { items[i] = ""; }
            }
        }
        public string Get(uint i) => i < items.Length ? items[i] : "";

        static string Utf8(byte[] b, int p)
        {
            int l = b[p]; p += (l & 0x80) != 0 ? 2 : 1;
            int u = b[p];
            if ((u & 0x80) != 0) { u = ((u & 0x7f) << 8) | b[p + 1]; p += 2; } else p += 1;
            return Encoding.UTF8.GetString(b, p, u);
        }
        static string Utf16(byte[] b, int p)
        {
            int l = U16(b, p); p += 2;
            if ((l & 0x8000) != 0) { l = ((l & 0x7fff) << 16) | U16(b, p); p += 2; }
            return Encoding.Unicode.GetString(b, p, l * 2);
        }
    }

    static (string? label, uint labelRes, uint iconRes) ReadManifest(byte[] b)
    {
        string? label = null; uint labelRes = 0, iconRes = 0;
        Pool? pool = null;
        int pos = U16(b, 2);
        while (pos + 8 <= b.Length)
        {
            int type = U16(b, pos);
            int size = (int)U32(b, pos + 4);
            if (size <= 0) break;
            if (type == 0x0001) pool = new Pool(b, pos);
            else if (type == 0x0102 && pool != null && pool.Get(U32(b, pos + 20)) == "application")
            {
                int attrStart = pos + 16 + U16(b, pos + 24);
                int asz = U16(b, pos + 26), cnt = U16(b, pos + 28);
                for (int k = 0; k < cnt; k++)
                {
                    int a = attrStart + k * asz;
                    var name = pool.Get(U32(b, a + 4));
                    int dt = b[a + 15];
                    uint data = U32(b, a + 16);
                    if (name == "label") { if (dt == 0x03) label = pool.Get(data); else if (dt == 0x01) labelRes = data; }
                    else if (name == "icon" && dt == 0x01) iconRes = data;
                }
                break;
            }
            pos += size;
        }
        return (label, labelRes, iconRes);
    }

    // Finds string values (names or file paths) for a resource id inside resources.arsc.
    static List<(bool isDefault, int density, string value)> Resolve(byte[] b, uint id)
    {
        var result = new List<(bool, int, string)>();
        int pkgId = (int)(id >> 24), typeId = (int)((id >> 16) & 0xff), entryId = (int)(id & 0xffff);
        Pool? global = null;
        int pos = U16(b, 2);
        while (pos + 8 <= b.Length)
        {
            int type = U16(b, pos);
            int size = (int)U32(b, pos + 4);
            if (size <= 0) break;
            if (type == 0x0001 && global == null) global = new Pool(b, pos);
            else if (type == 0x0200 && global != null && (int)U32(b, pos + 8) == pkgId)
            {
                int sub = pos + U16(b, pos + 2), end = Math.Min(pos + size, b.Length);
                while (sub + 8 <= end)
                {
                    int st = U16(b, sub), hdr = U16(b, sub + 2), ssz = (int)U32(b, sub + 4);
                    if (ssz <= 0) break;
                    if (st == 0x0201 && b[sub + 8] == typeId)
                    {
                        int entryCount = (int)U32(b, sub + 12);
                        int entriesStart = (int)U32(b, sub + 16);
                        int cfgSize = (int)U32(b, sub + 20);
                        bool def = true;
                        if (cfgSize >= 12) for (int i = 24; i < 32; i++) if (b[sub + i] != 0) { def = false; break; }
                        int density = cfgSize >= 16 ? U16(b, sub + 34) : 0;
                        if (entryId < entryCount)
                        {
                            uint off = U32(b, sub + hdr + entryId * 4);
                            if (off != 0xFFFFFFFF)
                            {
                                int ep = sub + entriesStart + (int)off;
                                bool complex = (U16(b, ep + 2) & 1) != 0;
                                if (!complex && b[ep + 11] == 0x03) result.Add((def, density, global.Get(U32(b, ep + 12))));
                            }
                        }
                    }
                    sub += ssz;
                }
            }
            pos += size;
        }
        return result;
    }

    static byte[]? ReadEntry(ZipArchive z, string name)
    {
        var e = z.GetEntry(name);
        if (e == null) return null;
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    static bool IsPng(byte[] b) => b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;

    public static (string? label, byte[]? icon) Read(string apkPath)
    {
        string? label = null; byte[]? icon = null;
        try
        {
            using var z = ZipFile.OpenRead(apkPath);
            var manifest = ReadEntry(z, "AndroidManifest.xml");
            var arsc = ReadEntry(z, "resources.arsc");
            if (manifest != null)
            {
                var (rawLabel, labelRes, iconRes) = ReadManifest(manifest);
                label = rawLabel;
                if (arsc != null)
                {
                    if (string.IsNullOrWhiteSpace(label) && labelRes != 0)
                    {
                        var c = Resolve(arsc, labelRes);
                        label = c.Where(x => x.isDefault).Select(x => x.value).FirstOrDefault() ?? c.Select(x => x.value).FirstOrDefault();
                    }
                    if (iconRes != 0)
                    {
                        var best = Resolve(arsc, iconRes)
                            .Where(x => x.value.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(x => x.density == 0 ? 160 : x.density).FirstOrDefault();
                        if (best.value != null)
                        {
                            var bytes = ReadEntry(z, best.value);
                            if (bytes != null && IsPng(bytes)) icon = bytes;
                        }
                    }
                }
            }
            if (icon == null)
            {
                var rx = new Regex(@"^res/(mipmap|drawable)[^/]*/[^/]*(ic_launcher|app_icon|icon)[^/]*\.png$", RegexOptions.IgnoreCase);
                var pick = z.Entries
                    .Where(e => rx.IsMatch(e.FullName) && !Regex.IsMatch(e.Name, "foreground|background|monochrome", RegexOptions.IgnoreCase))
                    .OrderByDescending(e => e.Length).FirstOrDefault();
                if (pick != null)
                {
                    var bytes = ReadEntry(z, pick.FullName);
                    if (bytes != null && IsPng(bytes)) icon = bytes;
                }
            }
        }
        catch (Exception ex) { Log.Write("Could not read app info: " + ex.Message); }
        if (label != null) { label = label.Trim(); if (label.Length == 0 || label.StartsWith("@") || label.StartsWith("res/")) label = null; }
        return (label, icon);
    }
}
