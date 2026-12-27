namespace GameLagDoctor.Models;

/// <summary>
/// DPC and interrupt load as the kernel counts it: shares of processor time and event rates.
/// Every figure is nullable on purpose, because a counter Windows does not publish must read as
/// missing rather than as zero - zero looks like a perfectly quiet machine.
/// </summary>
public sealed record DpcReading(
    double? DpcPercent,
    double? InterruptPercent,
    int WorstCore,
    double? WorstCoreDpc,
    double? DpcRate,
    double? InterruptsPerSecond,
    bool AnyAvailable)
{
    public static readonly DpcReading Unavailable = new(null, null, 0, null, null, null, false);

    public bool HasShare => DpcPercent is not null || InterruptPercent is not null;
    public double Share => (DpcPercent ?? 0) + (InterruptPercent ?? 0);
}

/// <summary>
/// How late a thread that asked for 1 ms was actually released, in milliseconds beyond the
/// request, over the measurement window. This is the delay a game thread feels when something
/// takes the CPU away from it.
/// </summary>
public sealed record SchedulingDelay(
    int Samples,
    double WindowSeconds,
    double MedianMs,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    int Over2Ms,
    int Over5Ms,
    int Over10Ms)
{
    public static readonly SchedulingDelay Empty = new(0, 0, 0, 0, 0, 0, 0, 0, 0);
    public bool HasSamples => Samples > 0;
}

/// <summary>
/// Whether the measuring thread is actually alive and producing samples, and whether the timer
/// resolution it depends on was really raised. Without this, a dead probe and a quiet machine
/// look exactly the same on screen.
/// </summary>
public sealed record ProbeState(
    bool Running,
    bool TimerResolutionRaised,
    bool HasSample,
    double SecondsSinceLastSample,
    string? Error)
{
    public static readonly ProbeState Stopped = new(false, false, false, 0, null);
}

public enum LatencyVerdictKind { Unknown, Quiet, SomeInterference, HeavyInterference }

/// <summary>The reading and the plain-language reading of it, kept together so the numbers stay beside the claim.</summary>
public sealed record LatencySnapshot(
    DpcReading Dpc,
    SchedulingDelay Delay,
    ProbeState Probe,
    LatencyVerdictKind Verdict,
    bool Measuring,
    DateTime StartedAt,
    DateTime StoppedAt)
{
    public static readonly LatencySnapshot Idle = new(DpcReading.Unavailable, SchedulingDelay.Empty, ProbeState.Stopped, LatencyVerdictKind.Unknown, false, DateTime.MinValue, DateTime.MinValue);
}
