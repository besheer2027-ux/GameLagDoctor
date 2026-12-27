using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>The two live numbers on the dashboard, read straight from the kernel.</summary>
public sealed class SystemMetricsService
{
    private ulong previousIdle;
    private ulong previousKernel;
    private ulong previousUser;
    private SystemMetrics last = new(0, 0);
    private DateTime lastSampleAt = DateTime.MinValue;

    public SystemMetricsService()
    {
        // The counters are deltas, so the very first reading has nothing to subtract. Priming
        // here means the first number the UI asks for is a measured one, not a 0%.
        try
        {
            if (NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
            {
                previousIdle = idle.Value;
                previousKernel = kernel.Value;
                previousUser = user.Value;
            }
            Thread.Sleep(60);
        }
        catch { }
    }

    public SystemMetrics Read()
    {
        // The CPU figure is a delta since the previous call, and two callers ask at different
        // rates (the dashboard once a second, the live monitor thirty times a second). Sharing
        // that state made each caller's number an artefact of whoever happened to call last, so
        // the reading is held for a short interval and everyone sees the same stable figure.
        if (DateTime.UtcNow - lastSampleAt < TimeSpan.FromMilliseconds(400)) return last;

        double cpu = 0;
        if (NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = (kernel.Value - previousKernel) + (user.Value - previousUser);
            var idleDelta = idle.Value - previousIdle;
            if (previousKernel != 0 && total > 0) cpu = Math.Clamp(100.0 * (total - idleDelta) / total, 0, 100);
            previousIdle = idle.Value;
            previousKernel = kernel.Value;
            previousUser = user.Value;
        }

        var memory = new MemoryStatus();
        NativeMethods.GlobalMemoryStatusEx(memory);
        last = new SystemMetrics(cpu, memory.MemoryLoad);
        lastSampleAt = DateTime.UtcNow;
        return last;
    }

    public MemoryStatus ReadMemory()
    {
        var memory = new MemoryStatus();
        NativeMethods.GlobalMemoryStatusEx(memory);
        return memory;
    }
}
