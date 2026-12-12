using System.Diagnostics;

namespace LiteEmu;

public static class Adb
{
    public static string Serial { get; set; } = "";
    public static bool Ready => File.Exists(Config.Current.AdbPath);

    static bool serverStarted;
    static readonly SemaphoreSlim serverGate = new(1, 1);

    static async Task EnsureServer()
    {
        await serverGate.WaitAsync();
        try
        {
            // ADB's server can be stopped outside LiteEmu. Check it every time instead
            // of trusting a process-local flag forever.
            var result = await Exec.RunAsync(Config.Current.AdbPath, "start-server", 15000);
            if (result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase) ||
                result.Contains("Timeout", StringComparison.OrdinalIgnoreCase))
            {
                serverStarted = false;
                Log.Write("ADB server could not start: " + result);
                return;
            }
            serverStarted = true;
        }
        finally { serverGate.Release(); }
    }

    public static async Task<string> Run(string args, int timeoutMs = 60000)
    {
        if (!Ready) return "ADB not found. Open Settings and press Download ADB.";
        await EnsureServer();
        if (!serverStarted) return "ADB server did not start. Check the ADB path and try again.";
        return await Exec.RunAsync(Config.Current.AdbPath, args, timeoutMs);
    }

    public static async Task<List<(string Serial, string State)>> Devices()
    {
        var o = await Run("devices", 15000);
        var list = new List<(string Serial, string State)>();
        foreach (var line in o.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("*") || t.StartsWith("List") || t.Length == 0) continue;
            var parts = t.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && (parts[1] == "device" || parts[1] == "offline" || parts[1] == "unauthorized"))
                list.Add((parts[0], parts[1]));
        }
        return list;
    }

    public static async Task<string> ConnectVm(Instance instance, int timeoutMs = 180000)
    {
        var serial = "127.0.0.1:" + instance.AdbPort;
        await Run("disconnect " + serial, 10000); // clear a stale offline transport
        var started = DateTime.UtcNow;
        var lastState = "not listed";
        while ((DateTime.UtcNow - started).TotalMilliseconds < timeoutMs)
        {
            var connect = await Run("connect " + serial, 10000);
            var devices = await Devices();
            var found = devices.FirstOrDefault(d => d.Serial == serial);
            if (found.Serial != null)
            {
                lastState = found.State;
                if (found.State == "device")
                {
                    Serial = serial;
                    Log.Write("ADB device is online: " + serial);
                    return "Online";
                }
            }
            else if (!string.IsNullOrWhiteSpace(connect))
                Log.Write("ADB connect: " + connect.Replace("\r", " ").Replace("\n", " ").Trim());

            await Task.Delay(3000);
        }
        Log.Write($"ADB connection timed out for {serial}. Last device state: {lastState}. Check that Android has fully booted and that its adbd TCP service is listening on guest port 5555.");
        return "Timed out; last state: " + lastState;
    }

    public static async Task<string> OnlineSerial()
    {
        var devices = await Devices();
        var online = devices.FirstOrDefault(d => d.State == "device" &&
            (string.IsNullOrEmpty(Serial) || d.Serial == Serial));
        if (online.Serial == null)
            online = devices.FirstOrDefault(d => d.State == "device");
        if (online.Serial == null)
        {
            Serial = "";
            var states = devices.Count == 0 ? "no ADB devices listed" :
                string.Join(", ", devices.Select(d => d.Serial + " [" + d.State + "]"));
            Log.Write("No online Android device. " + states + ". APK installation and shell commands need an online ADB device.");
            return "";
        }
        Serial = online.Serial;
        return online.Serial;
    }

    public static string CurrentSerial()
    {
        if (!string.IsNullOrEmpty(Serial)) return Serial;
        var rv = Vm.Running.Values.FirstOrDefault();
        return rv != null ? "127.0.0.1:" + rv.Inst.AdbPort : "";
    }

    public static string Need()
    {
        var s = CurrentSerial();
        if (s == "") Log.Write("No device. Start an instance, then press Refresh on the Apps page.");
        return s;
    }

    static Process? tapProc;
    static string tapSerial = "";

    public static void Tap(string serial, int x, int y)
    {
        try
        {
            if (!Ready) return;
            if (tapProc == null || tapProc.HasExited || tapSerial != serial)
            {
                try { tapProc?.Kill(true); } catch { }
                var psi = new ProcessStartInfo(Config.Current.AdbPath, $"-s {serial} shell")
                {
                    RedirectStandardInput = true, RedirectStandardOutput = true,
                    RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
                };
                tapProc = Process.Start(psi);
                tapSerial = serial;
                if (tapProc == null) return;
                tapProc.OutputDataReceived += (_, _) => { };
                tapProc.ErrorDataReceived += (_, _) => { };
                tapProc.BeginOutputReadLine();
                tapProc.BeginErrorReadLine();
            }
            tapProc.StandardInput.Write($"input tap {x} {y}\n");
            tapProc.StandardInput.Flush();
        }
        catch (Exception ex) { Log.Write("Tap error: " + ex.Message); }
    }
}
