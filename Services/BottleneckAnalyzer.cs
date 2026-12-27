using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// Turns the numbers into a stated inference about what limits the frame rate.
///
/// The CPU figure it uses is the captured process's own share of the machine, not the
/// machine-wide figure: on a 16-core machine a game using six threads flat out reads 37% of the
/// system, which could never reach a "CPU limited" threshold. Cores used is that same figure
/// expressed as whole cores, so the sentence can say what it actually measured.
/// </summary>
public static class BottleneckAnalyzer
{
    private const int MinimumFrames = 120;

    public static BottleneckAssessment Assess(FrameStats frames, double? gpuPercent, double? gameCpuPercent, double? busiestThreadPercent, double machineCpuPercent, bool hasFreshData)
    {
        var cores = Math.Max(1, Environment.ProcessorCount);
        var coresUsed = gameCpuPercent is double game ? game * cores / 100.0 : 0;

        // Without a live frame rate there is nothing to be limited by, so no verdict is offered.
        if (!frames.HasFrames || !hasFreshData || frames.FrameCount < MinimumFrames || gpuPercent is null)
            return new BottleneckAssessment(BottleneckKind.Unknown, gpuPercent, gameCpuPercent, busiestThreadPercent, machineCpuPercent, coresUsed, frames.SmoothedFps);

        var gpu = gpuPercent.Value;
        var cpuPercent = gameCpuPercent ?? machineCpuPercent;

        if (gpu >= 95) return new BottleneckAssessment(BottleneckKind.GpuLimited, gpu, cpuPercent, busiestThreadPercent, machineCpuPercent, coresUsed, frames.SmoothedFps);
        // A game bound by one thread reads about 100% on that thread while the machine sits at
        // 20%, so the busiest thread is the test that can actually fire. All cores busy is the
        // second case, and the machine-wide figure is the fallback when the process cannot be read.
        if (gpu <= 70 && ((busiestThreadPercent ?? 0) >= 90 || coresUsed >= cores * 0.85 || (gameCpuPercent is null && machineCpuPercent >= 90)))
            return new BottleneckAssessment(BottleneckKind.CpuLimited, gpu, cpuPercent, busiestThreadPercent, machineCpuPercent, coresUsed, frames.SmoothedFps);
        if (gpu >= 80) return new BottleneckAssessment(BottleneckKind.NearGpuLimit, gpu, cpuPercent, busiestThreadPercent, machineCpuPercent, coresUsed, frames.SmoothedFps);
        return new BottleneckAssessment(BottleneckKind.Balanced, gpu, cpuPercent, busiestThreadPercent, machineCpuPercent, coresUsed, frames.SmoothedFps);
    }
}
