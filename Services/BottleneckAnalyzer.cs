using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// Turns the numbers into a stated inference about what limits the frame rate. It is a
/// threshold reading of GPU utilisation, total CPU utilisation and the frame rate - never a
/// verdict about the hardware, and never a promise that changing something will help.
/// </summary>
public static class BottleneckAnalyzer
{
    private const int MinimumFrames = 120;

    public static BottleneckAssessment Assess(FrameStats frames, double? gpuPercent, double cpuPercent)
    {
        if (!frames.HasFrames || frames.FrameCount < MinimumFrames || gpuPercent is null)
            return new BottleneckAssessment(BottleneckKind.Unknown, gpuPercent, cpuPercent, frames.Fps);

        var gpu = gpuPercent.Value;
        if (gpu >= 95) return new BottleneckAssessment(BottleneckKind.GpuLimited, gpu, cpuPercent, frames.Fps);
        if (cpuPercent >= 90 && gpu <= 70) return new BottleneckAssessment(BottleneckKind.CpuLimited, gpu, cpuPercent, frames.Fps);
        if (gpu >= 80) return new BottleneckAssessment(BottleneckKind.NearGpuLimit, gpu, cpuPercent, frames.Fps);
        return new BottleneckAssessment(BottleneckKind.Balanced, gpu, cpuPercent, frames.Fps);
    }
}
