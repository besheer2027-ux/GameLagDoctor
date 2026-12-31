using System.Diagnostics;
using System.Runtime.InteropServices;
using GameLagDoctor.Core.Journal;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>One thing competing for the machine, with the numbers it was measured at.</summary>
public sealed record LoadItem(string Name, double CpuPercent, double DiskMbPerSecond, bool Pausable, string? ServiceName)
{
    public bool IsService => ServiceName is not null;
}

/// <summary>
/// What is actually competing for the machine during play, measured rather than listed from a
/// fixed set of names: CPU from each process's processor time, disk from the I/O counters the
/// kernel keeps per process.
///
/// Only Windows services can be paused, and only services that are not part of running Windows
/// itself. Stopping a service is journalled and the session's restore starts it again. His own
/// applications are reported and never touched: suspending or killing them cannot be undone, and
/// claiming a gain from something that cannot be put back is exactly what this app is not for.
/// </summary>
public sealed class BackgroundLoadService
{
    private const double MinimumCpuPercent = 0.5;
    private const double MinimumDiskMbPerSecond = 0.5;
    private const int TopCount = 8;

    /// <summary>Services Windows needs to keep running; never offered for pausing.</summary>
    private static readonly HashSet<string> NeverPause = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "Power", "PlugPlay", "EventLog", "Winmgmt",
        "gpsvc", "Schedule", "BrokerInfrastructure", "SystemEventsBroker", "CryptSvc",
        "LSM", "SamSs", "Winlogon", "ProfSvc", "Themes", "AudioSrv", "Audiosrv", "Dhcp",
        "Dnscache", "nsi", "LanmanWorkstation", "LanmanServer", "Wcmsvc", "NlaSvc"
    };

    private readonly IWmiClient wmi;
    private readonly IPowerShellRunner powerShell;
    private readonly ChangeJournalService journal;

    private readonly Dictionary<int, (TimeSpan Cpu, ulong Bytes)> previous = new();
    private DateTime previousAt = DateTime.MinValue;
    private int primed;
    private readonly List<string> paused = new();

    public BackgroundLoadService(IWmiClient wmi, IPowerShellRunner powerShell, ChangeJournalService journal)
    {
        this.wmi = wmi;
        this.powerShell = powerShell;
        this.journal = journal;
    }

    /// <summary>What this session has paused so far, by service name, for the card and the report.</summary>
    public IReadOnlyList<string> Paused
    {
        get { lock (paused) return paused.ToArray(); }
    }

    public void ForgetPaused()
    {
        lock (paused) paused.Clear();
    }

    /// <summary>Top consumers right now, with the services among them marked pausable.</summary>
    public IReadOnlyList<LoadItem> Sample()
    {
        // Every figure here is a delta between two readings, so the first pass had nothing to
        // subtract: every percentage came out zero and the list came back empty, which reads on
        // the page as "nothing is competing" when nothing had been measured yet. The baseline is
        // taken here, one short interval apart, so one call already carries real numbers.
        if (Volatile.Read(ref primed) == 0) Prime();

        var now = DateTime.UtcNow;
        double elapsedMs;
        lock (previous) elapsedMs = previousAt == DateTime.MinValue ? 0 : (now - previousAt).TotalMilliseconds;
        var cores = Math.Max(1, ProcessorTopology.ActiveLogicalProcessors);

        var serviceByPid = new Dictionary<int, string>();
        try
        {
            foreach (var row in wmi.Query("SELECT Name, State, ProcessId FROM Win32_Service WHERE State = 'Running'", "Name", "State", "ProcessId"))
            {
                if (!row.TryGetValue("ProcessId", out var pidText) || !int.TryParse(pidText, out var pid) || pid <= 4) continue;
                if (!row.TryGetValue("Name", out var name) || string.IsNullOrWhiteSpace(name)) continue;
                serviceByPid[pid] = name;
            }
        }
        catch { }

        var items = new List<LoadItem>();
        var seen = new Dictionary<int, (TimeSpan Cpu, ulong Bytes)>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                var id = process.Id;
                if (id <= 4 || id == Environment.ProcessId) continue;

                var cpu = process.TotalProcessorTime;
                var bytes = ReadIoBytes(process);
                seen[id] = (cpu, bytes);

                double cpuPercent = 0, diskMb = 0;
                (TimeSpan Cpu, ulong Bytes) before;
                if (elapsedMs > 0 && previous.TryGetValue(id, out before))
                {
                    cpuPercent = Math.Clamp(100.0 * (cpu - before.Cpu).TotalMilliseconds / elapsedMs / cores, 0, 100);
                    if (bytes > before.Bytes) diskMb = (bytes - before.Bytes) / 1048576.0 / (elapsedMs / 1000.0);
                }

                if (cpuPercent < MinimumCpuPercent && diskMb < MinimumDiskMbPerSecond) continue;

                string? service = null;
                serviceByPid.TryGetValue(id, out service);
                var pausable = service is not null && !NeverPause.Contains(service);
                items.Add(new LoadItem(process.ProcessName, Math.Round(cpuPercent, 1), Math.Round(diskMb, 1), pausable, service));
            }
            catch { }
            finally { process.Dispose(); }
        }

        lock (previous)
        {
            previous.Clear();
            foreach (var pair in seen) previous[pair.Key] = pair.Value;
            previousAt = now;
        }

        return items
            .OrderByDescending(item => item.CpuPercent)
            .ThenByDescending(item => item.DiskMbPerSecond)
            .Take(TopCount)
            .ToList();
    }

    /// <summary>
    /// The first half of a delta: read every process once, wait a moment, and let the caller's own
    /// pass do the measuring. Called once, on the thread that samples, never on the UI thread.
    /// </summary>
    private void Prime()
    {
        var baseline = new Dictionary<int, (TimeSpan Cpu, ulong Bytes)>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id > 4) baseline[process.Id] = (process.TotalProcessorTime, ReadIoBytes(process));
            }
            catch { }
            finally { process.Dispose(); }
        }

        lock (previous)
        {
            previous.Clear();
            foreach (var pair in baseline) previous[pair.Key] = pair.Value;
            previousAt = DateTime.UtcNow;
        }

        Interlocked.Exchange(ref primed, 1);
        // Long enough for a busy process to have moved, short enough that the card does not wait.
        Thread.Sleep(300);
    }

    /// <summary>
    /// Stops one service and journals it, so the session's restore starts it again. Nothing is
    /// stopped without being recorded first.
    /// </summary>
    public OperationMessage Pause(LoadItem item)
    {
        if (item.ServiceName is not string service) return new OperationMessage(nameof(Core.S.CannotPauseAnApplication));
        if (NeverPause.Contains(service)) return new OperationMessage(nameof(Core.S.CannotPauseASystemService));

        try
        {
            journal.Record(new JournalEntry
            {
                Kind = ChangeKind.ServiceState,
                Target = service,
                Existed = true,
                PreviousValue = "running"
            });
            powerShell.RunDetached("Stop-Service -Name '" + service.Replace("'", "''") + "' -Force -ErrorAction SilentlyContinue");
            lock (paused) if (!paused.Contains(service)) paused.Add(service);
            return new OperationMessage(nameof(Core.S.ServicePausedForTheSession), service);
        }
        catch (Exception ex)
        {
            return new OperationMessage(nameof(Core.S.CouldNotPauseService), service, ex.Message);
        }
    }

    private static ulong ReadIoBytes(Process process)
    {
        try
        {
            if (!GetProcessIoCounters(process.Handle, out var counters)) return 0;
            return counters.ReadTransferCount + counters.WriteTransferCount + counters.OtherTransferCount;
        }
        catch
        {
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);
}
