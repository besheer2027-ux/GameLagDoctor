namespace GameLagDoctor.Models;

/// <summary>
/// Frame rate summary for the frames captured so far. The lows are computed from the
/// frametime distribution, not from an average: the 1% low is the frame rate of the
/// slowest 1% of frames, and the 0.1% low is the slowest 0.1%.
/// </summary>
public sealed record FrameStats(
    int FrameCount,
    int FramesInWindow,
    double Fps,
    double SmoothedFps,
    double OnePercentLowFps,
    double PointOnePercentLowFps,
    double AverageFrameTimeMs,
    double WorstFrameTimeMs)
{
    public static readonly FrameStats Empty = new(0, 0, 0, 0, 0, 0, 0, 0);
    public bool HasFrames => FrameCount > 0;
}

public enum CaptureState { Idle, Starting, WaitingForFrames, Capturing, Failed }

/// <summary>One captured frame: when it happened on PresentMon's own clock, and how long it took.</summary>
public readonly record struct FramePoint(double TimeMs, double FrameTimeMs);

/// <summary>Everything the Live Monitor shows at one moment.</summary>
public sealed class LiveMonitorSnapshot
{
    public CaptureState State { get; init; } = CaptureState.Idle;
    public string? StatusKey { get; init; }
    public object?[] StatusArgs { get; init; } = Array.Empty<object?>();
    public string? Application { get; init; }
    public int ApplicationProcessId { get; init; }
    public FrameStats Frames { get; init; } = FrameStats.Empty;
    public double? GpuPercent { get; init; }
    public double CpuPercent { get; init; }
    public double? GameCpuPercent { get; init; }
    public double? BusiestThreadPercent { get; init; }
    public double SecondsSinceLastFrame { get; init; } = double.MaxValue;
    public BottleneckAssessment Bottleneck { get; init; } = BottleneckAssessment.Unknown;
    public IReadOnlyList<FramePoint> RecentFrames { get; init; } = Array.Empty<FramePoint>();
    public int TargetProcessId { get; init; }
    public bool Targeted { get; init; }
    public DateTime StartedAt { get; init; } = DateTime.MinValue;

    public bool IsCapturing => State is CaptureState.Capturing or CaptureState.WaitingForFrames or CaptureState.Starting;
}

public enum BottleneckKind { Unknown, GpuLimited, CpuLimited, NearGpuLimit, Balanced }

/// <summary>
/// A stated inference, never a bare verdict: the kind of limit and the numbers it was read from.
/// </summary>
public sealed record BottleneckAssessment(
    BottleneckKind Kind,
    double? GpuPercent,
    double? GameCpuPercent,
    double? BusiestThreadPercent,
    double MachineCpuPercent,
    double CoresUsed,
    double Fps)
{
    public static readonly BottleneckAssessment Unknown = new(BottleneckKind.Unknown, null, null, null, 0, 0, 0);
}
