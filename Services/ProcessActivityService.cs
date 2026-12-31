using System.Diagnostics;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// Reads the machine's own process list once a second on a background thread: the busiest
/// processes by CPU and the largest by memory. Nothing here is synthesised; a process that
/// cannot be read is skipped rather than reported as zero.
///
/// CPU percent is the change in a process's total processor time between two samples divided
/// by the elapsed wall time and the core count, so 100% means every core busy.
/// </summary>
public sealed class ProcessActivityService : IDisposable
{
    private const int TopCount = 3;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly object gate = new();
    private readonly Dictionary<int, TimeSpan> previousCpu = new();

    private System.Threading.Timer? timer;
    private MachineActivity current = MachineActivity.Empty;
    private DateTime previousSampleAt = DateTime.MinValue;
    private int sampling;
    private volatile bool running;

    /// <summary>
    /// The last process the user brought to the front that is not this app and not a desktop
    /// component. Clicking Start inside our own window makes the foreground window ours, so the
    /// target has to be remembered from a moment when it was not.
    /// </summary>
    public int? LastForegroundProcessId { get; private set; }
    public string? LastForegroundName { get; private set; }

    public MachineActivity Current
    {
        get { lock (gate) return current; }
    }

    public void Start()
    {
        lock (gate)
        {
            if (timer is not null) return;
            running = true;
            timer = new System.Threading.Timer(_ => Sample(), null, TimeSpan.Zero, Interval);
        }
    }

    public void Stop()
    {
        System.Threading.Timer? stopping;
        lock (gate)
        {
            stopping = timer;
            timer = null;
            running = false;
            previousCpu.Clear();
            previousSampleAt = DateTime.MinValue;
            current = MachineActivity.Empty;
        }
        if (stopping is not null)
        {
            try { stopping.Dispose(); } catch { }
        }
    }

    private void Sample()
    {
        if (!running) return;
        RememberForeground();
        if (Interlocked.Exchange(ref sampling, 1) == 1) return;
        try
        {
            var now = DateTime.UtcNow;
            double elapsedMs;
            lock (gate) elapsedMs = previousSampleAt == DateTime.MinValue ? 0 : (now - previousSampleAt).TotalMilliseconds;

            var cores = Math.Max(1, ProcessorTopology.ActiveLogicalProcessors);
            var seen = new Dictionary<int, TimeSpan>();
            var cpu = new List<LiveProcessSample>();
            var memory = new List<LiveProcessSample>();
            var count = 0;

            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    var id = process.Id;
                    var name = process.ProcessName;
                    var total = process.TotalProcessorTime;
                    var memoryMb = process.WorkingSet64 / 1048576.0;
                    seen[id] = total;
                    count++;

                    var percent = 0.0;
                    if (elapsedMs > 0 && previousCpu.TryGetValue(id, out var before) && total > before)
                    {
                        percent = 100.0 * (total - before).TotalMilliseconds / elapsedMs / cores;
                    }

                    var sample = new LiveProcessSample(name, id, percent, memoryMb);
                    cpu.Add(sample);
                    memory.Add(sample);
                }
                catch
                {
                    // Protected or already-exited processes cannot be read; they are left out.
                }
                finally
                {
                    process.Dispose();
                }
            }

            var topCpu = elapsedMs > 0
                ? cpu.OrderByDescending(item => item.CpuPercent).Take(TopCount).ToList()
                : new List<LiveProcessSample>();
            var topMemory = memory.OrderByDescending(item => item.MemoryMb).Take(TopCount).ToList();

            if (!running) return;

            lock (gate)
            {
                previousCpu.Clear();
                foreach (var pair in seen) previousCpu[pair.Key] = pair.Value;
                previousSampleAt = now;
                current = new MachineActivity(topCpu, topMemory, now, count);
            }
        }
        catch
        {
            // A failed pass leaves the previous reading in place rather than blanking the page.
        }
        finally
        {
            Volatile.Write(ref sampling, 0);
        }
    }

    /// <summary>
    /// The last process the user brought to the front that is neither this app nor a desktop
    /// component. Clicking Start inside our own window makes the foreground window ours, so the
    /// capture target has to be remembered from a moment when it was not.
    /// </summary>
    private void RememberForeground()
    {
        try
        {
            var handle = Infrastructure.NativeMethods.GetForegroundWindow();
            if (handle == IntPtr.Zero) return;
            Infrastructure.NativeMethods.GetWindowThreadProcessId(handle, out var processId);
            if (processId == 0 || processId == Environment.ProcessId) return;
            using var process = Process.GetProcessById((int)processId);
            var name = process.ProcessName;
            if (DesktopNames.Contains(name)) return;
            LastForegroundProcessId = (int)processId;
            LastForegroundName = name + ".exe";
        }
        catch { }
    }

    private static readonly HashSet<string> DesktopNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "dwm", "explorer", "csrss", "winlogon", "SearchHost", "StartMenuExperienceHost",
        "ShellExperienceHost", "LockApp", "TextInputHost", "GameLagDoctor"
    };

    public void Dispose() => Stop();
}
