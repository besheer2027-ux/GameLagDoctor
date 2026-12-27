using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// Two readings of the same thing: how much of the machine is being spent on deferred work
/// (the kernel's own DPC and interrupt counters), and how late that makes a normal thread
/// (measured directly). The verdict is derived from those numbers and always shown beside them.
/// </summary>
public sealed class LatencyService : IDisposable
{
    private static readonly TimeSpan CounterInterval = TimeSpan.FromSeconds(1);

    private readonly DpcCounters counters = new();
    private readonly SchedulingDelayProbe probe = new();

    private DpcReading lastDpc = DpcReading.Unavailable;
    private DateTime readAt = DateTime.MinValue;
    private DateTime startedAt = DateTime.MinValue;

    public bool IsMeasuring { get; private set; }

    public bool DpcCountersAvailable => counters.IsAvailable;

    public void Start()
    {
        if (IsMeasuring) return;
        IsMeasuring = true;
        startedAt = DateTime.UtcNow;
        lastDpc = DpcReading.Unavailable;
        readAt = DateTime.MinValue;
        probe.Start();
    }

    public void Stop()
    {
        if (!IsMeasuring) return;
        IsMeasuring = false;
        probe.Stop();
    }

    public LatencySnapshot Snapshot()
    {
        if (!IsMeasuring) return LatencySnapshot.Idle;

        if (DateTime.UtcNow - readAt >= CounterInterval)
        {
            lastDpc = counters.Read();
            readAt = DateTime.UtcNow;
        }

        var delay = probe.Current;
        var verdict = Judge(lastDpc, delay);
        return new LatencySnapshot(lastDpc, delay, verdict, true, startedAt);
    }

    /// <summary>
    /// The plain reading of the numbers. The thresholds are ours and they are simple on
    /// purpose: what matters is whether a thread was held up long enough for a person to see.
    /// </summary>
    private static LatencyVerdictKind Judge(DpcReading dpc, SchedulingDelay delay)
    {
        if (!delay.HasSamples) return LatencyVerdictKind.Unknown;

        var share = dpc.Available ? dpc.Total + dpc.InterruptTotal : 0;
        if (delay.Over10Ms > 0 || delay.MaxMs >= 15 || share > 5) return LatencyVerdictKind.HeavyInterference;
        if (delay.Over5Ms > 0 || delay.MaxMs >= 5 || share > 1.5) return LatencyVerdictKind.SomeInterference;
        return LatencyVerdictKind.Quiet;
    }

    public void Dispose()
    {
        probe.Stop();
        counters.Dispose();
    }
}
