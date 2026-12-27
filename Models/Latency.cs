namespace GameLagDoctor.Models;

/// <summary>
/// DPC and interrupt load as the kernel counts it: shares of processor time and event rates.
/// This is how busy the machine is with deferred work, not how long any one DPC took.
/// </summary>
public sealed record DpcReading(
    double Total,
    double InterruptTotal,
    int WorstCore,
    double WorstCoreDpc,
    double DpcRate,
    double InterruptsPerSecond,
    bool Available)
{
    public static readonly DpcReading Unavailable = new(0, 0, 0, 0, 0, 0, false);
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

public enum LatencyVerdictKind { Unknown, Quiet, SomeInterference, HeavyInterference }

/// <summary>The reading and the plain-language reading of it, kept together so the numbers stay beside the claim.</summary>
public sealed record LatencySnapshot(
    DpcReading Dpc,
    SchedulingDelay Delay,
    LatencyVerdictKind Verdict,
    bool Measuring,
    DateTime StartedAt)
{
    public static readonly LatencySnapshot Idle = new(DpcReading.Unavailable, SchedulingDelay.Empty, LatencyVerdictKind.Unknown, false, DateTime.MinValue);
}
