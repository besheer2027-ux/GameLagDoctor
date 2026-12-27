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

    public static BottleneckAssessment Assess(FrameStats frames, double? gpuPercent, double? gameCpuPercent, double machineCpuPercent, bool hasFreshData)
    {
        var cores = Math.Max(1, Environment.ProcessorCount);
        var coresUsed = gameCpuPercent is double game ? game * cores / 100.0 : 0;

        // Without a live frame rate there is nothing to be limited by, so no verdict is offered.
        if (!frames.HasFrames || !hasFreshData || frames.FrameCount < MinimumFrames || gpuPercent is null)
            return new BottleneckAssessment(BottleneckKind.Unknown, gpuPercent, gameCpuPercent, machineCpuPercent, coresUsed, frames.SmoothedFps);

        var gpu = gpuPercent.Value;
        var cpuPercent = gameCpuPercent ?? machineCpuPercent;

        if (gpu >= 95) return new BottleneckAssessment(BottleneckKind.GpuLimited, gpu, cpuPercent, machineCpuPercent, coresUsed, frames.SmoothedFps);
        if (gpu <= 70 && (coresUsed >= cores * 0.85 || (gameCpuPercent is null && machineCpuPercent >= 90)))
            return new BottleneckAssessment(BottleneckKind.CpuLimited, gpu, cpuPercent, machineCpuPercent, coresUsed, frames.SmoothedFps);
        if (gpu >= 80) return new BottleneckAssessment(BottleneckKind.NearGpuLimit, gpu, cpuPercent, machineCpuPercent, coresUsed, frames.SmoothedFps);
        return new BottleneckAssessment(BottleneckKind.Balanced, gpu, cpuPercent, machineCpuPercent, coresUsed, frames.SmoothedFps);
    }
}
