using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>The two live numbers on the dashboard, read straight from the kernel.</summary>
public sealed class SystemMetricsService
{
    private ulong previousIdle;
    private ulong previousKernel;
    private ulong previousUser;

    public SystemMetrics Read()
    {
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
        return new SystemMetrics(cpu, memory.MemoryLoad);
    }

    public MemoryStatus ReadMemory()
    {
        var memory = new MemoryStatus();
        NativeMethods.GlobalMemoryStatusEx(memory);
        return memory;
    }
}
