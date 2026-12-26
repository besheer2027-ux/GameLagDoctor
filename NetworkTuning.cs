using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.Json;
using Microsoft.Win32;

namespace GameLagDoctor;

/// <summary>
/// Measures connection quality and applies reversible Windows networking tweaks
/// for a gaming session. Every value it changes is snapshotted first and restored
/// on demand, on session stop, or at the next launch after a crash.
/// </summary>
internal static class NetworkTuning
{
    public sealed class Stats
    {
        public string Target = "";
        public int Sent, Received;
        public double Min, Max, Sum, JitterSum;
        public int Last = -1;
        public double Avg => Received == 0 ? 0 : Sum / Received;
        public double LossPct => Sent == 0 ? 0 : 100.0 * (Sent - Received) / Sent;
        public double Jitter => Received < 2 ? 0 : JitterSum / (Received - 1);
        public bool HasData => Received > 0;
    }

    private sealed class RegEntry
    {
        public string Path = ""; public string Name = ""; public bool Existed; public int Value;
    }

    private sealed class ServiceEntry
    {
        public string Name = ""; public bool WasRunning;
    }

    private sealed class Snapshot
    {
        public List<ServiceEntry> Services { get; set; } = new();
        public List<RegEntry> Registry { get; set; } = new();
        public bool NicPowerChanged { get; set; }
        public string? QosName { get; set; }
        public bool Applied { get; set; }
    }

    private static readonly string snapshotPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameLagDoctor", "pending-network.json");

    private const string SystemProfile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string QosPolicyName = "GameLagDoctor-Game";

    private static Snapshot snapshot = new();

    public static bool IsApplied { get { Load(); return snapshot.Applied; } }

    private static void Load()
    {
        try
        {
            if (File.Exists(snapshotPath))
                snapshot = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(snapshotPath)) ?? new Snapshot();
        }
        catch { /* keep an empty snapshot; nothing is applied then */ }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
            var temp = snapshotPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot));
            File.Move(temp, snapshotPath, true);
        }
        catch { }
    }

    private static void Clear()
    {
        try { if (File.Exists(snapshotPath)) File.Delete(snapshotPath); } catch { }
        snapshot = new Snapshot();
    }

    public static string PickTarget()
    {
        try
        {
            var r = SystemInspector.RunCapture("powershell.exe",
                "-NoProfile -NonInteractive -Command \"(Get-NetRoute -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Sort-Object RouteMetric | Select-Object -First 1).NextHop\"", 9000);
            var line = r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .FirstOrDefault(l => l.Count(c => c == '.') == 3 && l.Split('.').All(p => int.TryParse(p, out _)));
            if (!string.IsNullOrWhiteSpace(line)) return line!;
        }
        catch { }
        return "1.1.1.1";
    }

    public static Stats Measure(int seconds, string target, Action<Stats>? onSample, CancellationToken token)
    {
        var stats = new Stats { Target = target };
        int? previous = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!token.IsCancellationRequested && clock.Elapsed.TotalSeconds < seconds)
        {
            try
            {
                using var ping = new Ping();
                var reply = ping.Send(target, 1500);
                stats.Sent++;
                if (reply.Status == IPStatus.Success)
                {
                    var ms = (int)reply.RoundtripTime;
                    stats.Received++;
                    stats.Sum += ms;
                    if (stats.Received == 1 || ms < stats.Min) stats.Min = ms;
                    if (ms > stats.Max) stats.Max = ms;
                    if (previous.HasValue) stats.JitterSum += Math.Abs(ms - previous.Value);
                    previous = ms; stats.Last = ms;
                }
                else { previous = null; stats.Last = -1; }
            }
            catch { stats.Sent++; previous = null; stats.Last = -1; }
            try { onSample?.Invoke(stats); } catch { }
            if (token.WaitHandle.WaitOne(400)) break;
        }
        return stats;
    }

    public static string Verdict(Stats s)
    {
        if (!s.HasData) return "none";
        if (s.LossPct >= 3 || s.Jitter >= 40 || s.Avg >= 150) return "bad";
        if (s.LossPct >= 1 || s.Jitter >= 20 || s.Avg >= 80) return "ok";
        return "good";
    }

    private static void Capture(RegistryKey root, string path, string name)
    {
        if (snapshot.Registry.Any(e => e.Path == path && e.Name == name)) return;
        var entry = new RegEntry { Path = path, Name = name };
        try
        {
            using var key = root.OpenSubKey(path, false);
            if (key != null)
            {
                var raw = key.GetValue(name);
                if (raw is int i) { entry.Existed = true; entry.Value = i; }
            }
        }
        catch { }
        snapshot.Registry.Add(entry);
    }

    private static bool SetDword(RegistryKey root, string path, string name, int value)
    {
        try
        {
            using var key = root.CreateSubKey(path, true);
            if (key == null) return false;
            key.SetValue(name, value, RegistryValueKind.DWord);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Starts PowerShell without waiting, so session start and app exit never block on it.</summary>
    private static void RunDetached(string script)
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"" + script + "\"")
            { UseShellExecute = false, CreateNoWindow = true };
            Process.Start(psi)?.Dispose();
        }
        catch { }
    }

    private static bool IsRunning(string serviceName)
    {
        try
        {
            var result = SystemInspector.RunCapture("sc.exe", "query " + serviceName, 5000);
            return result.Output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static string[] InterfaceGuids()
    {
        try
        {
            using var interfaces = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces");
            return interfaces?.GetSubKeyNames() ?? Array.Empty<string>();
        }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>Applies the selected tweaks. Returns human-readable result lines.</summary>
    public static List<(string En, string Ar)> Apply(string? gameExe, bool disableNagle, bool disableThrottle, bool nicPower, bool qos, bool backgroundGuard)
    {
        Load();
        var lines = new List<(string, string)>();
        var root = Registry.LocalMachine;

        if (disableNagle)
        {
            var changed = 0;
            foreach (var guid in InterfaceGuids())
            {
                var path = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + guid;
                Capture(root, path, "TcpAckFrequency");
                Capture(root, path, "TCPNoDelay");
                if (SetDword(root, path, "TcpAckFrequency", 1) & SetDword(root, path, "TCPNoDelay", 1)) changed++;
            }
            lines.Add(changed > 0
                ? ($"Nagle values saved on {changed} adapter(s). Windows reads them when the network stack starts, so they take effect after a restart or after the adapter is disabled and enabled again.", $"قيم Nagle اتحفظت على {changed} كارت شبكة. ويندوز بيقراها وقت تشغيل الشبكة، فهي بتشتغل بعد ريستارت أو بعد تعطيل الكارت وتشغيله تاني.")
                : ("Nagle could not be changed. Run the app as administrator.", "مش قادر أعدّل Nagle. شغّل البرنامج كمسؤول."));
        }

        if (disableThrottle)
        {
            Capture(root, SystemProfile, "NetworkThrottlingIndex");
            Capture(root, SystemProfile, "SystemResponsiveness");
            var a = SetDword(root, SystemProfile, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF));
            var b = SetDword(root, SystemProfile, "SystemResponsiveness", 10);
            lines.Add(a && b
                ? ("Network throttling values saved. Windows reads them at boot, so they apply after a restart.", "قيم تقييد الشبكة اتحفظت. ويندوز بيقراها وقت الإقلاع، فهي بتشتغل بعد ريستارت.")
                : ("Windows network throttling could not be changed.", "مش قادر أعدّل تقييد الشبكة في ويندوز."));
        }

        if (nicPower && !snapshot.NicPowerChanged)
        {
            RunDetached("Get-NetAdapter -Physical | Where-Object { $_.Status -eq 'Up' } | ForEach-Object { try { Disable-NetAdapterPowerManagement -Name $_.Name -NoRestart -ErrorAction Stop } catch { } }");
            snapshot.NicPowerChanged = true;
            lines.Add(("Adapter power saving is turned off for this session, so Windows cannot park the network card.", "توفير الطاقة لكارت الشبكة بيتقفل في الجلسة، فويندوز مش هيوقف الكارت."));
        }

        if (backgroundGuard)
        {
            var stopped = 0;
            foreach (var name in new[] { "DoSvc", "wuauserv", "BITS" })
            {
                if (snapshot.Services.Any(entry => entry.Name == name)) continue;
                if (!IsRunning(name)) continue;
                snapshot.Services.Add(new ServiceEntry { Name = name, WasRunning = true });
                RunDetached("Stop-Service -Name '" + name + "' -Force -ErrorAction SilentlyContinue");
                stopped++;
            }
            if (stopped > 0)
                lines.Add(($"Background downloads paused for the session ({stopped} Windows service(s)), so the game gets the bandwidth they were using.", $"تحميلات الخلفية اتوقفت في الجلسة ({stopped} خدمة ويندوز)، فاللعبة تاخد الباندويدث اللي كانوا بياخدوه."));
            else
                lines.Add(("No background download service was running, so there was nothing to pause.", "مفيش خدمة تحميل في الخلفية شغالة، فمفيش حاجة تتوقف."));
        }

        if (qos)
        {
            if (string.IsNullOrWhiteSpace(gameExe) || !File.Exists(gameExe))
            {
                lines.Add(("Traffic priority (QoS) needs a running game with a known path.", "أولوية الترافيك (QoS) محتاجة لعبة شغالة ومسارها معروف."));
            }
            else
            {
                var safe = gameExe!.Replace("'", "''");
                RunDetached("Remove-NetQoSPolicy -Name '" + QosPolicyName + "' -ErrorAction SilentlyContinue; New-NetQoSPolicy -Name '" + QosPolicyName + "' -AppPathNameMatchCondition '" + safe + "' -DSCPAction 46 -NetworkProfile All");
                snapshot.QosName = QosPolicyName;
                lines.Add(("The game's traffic is marked high priority (DSCP 46). Your router decides whether it honours that.", "ترافيك اللعبة بيتحدد كأولوية عالية (DSCP 46). الراوتر هو اللي بيقرر يحترم ده ولا لأ."));
            }
        }

        snapshot.Applied = snapshot.Registry.Count > 0 || snapshot.NicPowerChanged || snapshot.QosName != null || snapshot.Services.Count > 0;
        Save();
        return lines;
    }

    /// <summary>Restores every value changed by Apply.</summary>
    public static List<(string En, string Ar)> Restore()
    {
        Load();
        var lines = new List<(string, string)>();
        var root = Registry.LocalMachine;

        foreach (var entry in snapshot.Registry.ToArray())
        {
            try
            {
                using var key = root.OpenSubKey(entry.Path, true);
                if (key == null) { snapshot.Registry.Remove(entry); continue; }
                if (entry.Existed) key.SetValue(entry.Name, entry.Value, RegistryValueKind.DWord);
                else key.DeleteValue(entry.Name, false);
                snapshot.Registry.Remove(entry);
                Save();
            }
            catch { /* keep for a later retry */ }
        }
        if (snapshot.Registry.Count == 0 && lines.Count == 0)
            lines.Add(("Registry values are back to their original settings.", "قيم الريجستري رجعت لإعداداتها الأصلية."));

        foreach (var service in snapshot.Services.ToArray())
        {
            if (service.WasRunning) RunDetached("Start-Service -Name '" + service.Name + "' -ErrorAction SilentlyContinue");
            snapshot.Services.Remove(service);
        }
        if (snapshot.Services.Count == 0 && snapshot.Registry.Count > 0) { }

        if (snapshot.NicPowerChanged)
        {
            RunDetached("Get-NetAdapter -Physical | ForEach-Object { try { Enable-NetAdapterPowerManagement -Name $_.Name -NoRestart -ErrorAction Stop } catch { } }");
            snapshot.NicPowerChanged = false;
            lines.Add(("Adapter power saving is back on.", "توفير طاقة كارت الشبكة رجع شغال."));
        }

        if (snapshot.QosName != null)
        {
            RunDetached("Remove-NetQoSPolicy -Name '" + QosPolicyName + "' -ErrorAction SilentlyContinue");
            snapshot.QosName = null;
            lines.Add(("The game's traffic priority rule was removed.", "قاعدة أولوية ترافيك اللعبة اتشالت."));
        }

        snapshot.Applied = snapshot.Registry.Count > 0 || snapshot.NicPowerChanged || snapshot.QosName != null || snapshot.Services.Count > 0;
        if (!snapshot.Applied) Clear(); else Save();
        return lines;
    }

    /// <summary>Called at startup: undoes a session that never ended cleanly.</summary>
    public static void RestorePending()
    {
        Load();
        if (!snapshot.Applied && snapshot.Registry.Count == 0 && !snapshot.NicPowerChanged && snapshot.QosName == null && snapshot.Services.Count == 0) return;
        try { Restore(); } catch { }
    }
}
