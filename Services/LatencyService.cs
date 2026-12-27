using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// Two readings of the same thing: how much of the machine is being spent on deferred work
/// (the kernel's own DPC and interrupt counters), and how late that makes a normal thread
/// (measured directly). The verdict is derived from those numbers and always shown beside them.
///
/// A reading is never called quiet because nothing arrived: no samples, or a probe whose timer
/// resolution was never raised, both come out as unknown with the reason attached.
/// </summary>
public sealed class LatencyService : IDisposable
{
    private static readonly TimeSpan CounterInterval = TimeSpan.FromSeconds(1);

    private readonly DpcCounters counters = new();
    private readonly SchedulingDelayProbe probe = new();

    private DpcReading lastDpc = DpcReading.Unavailable;
    private DateTime readAt = DateTime.MinValue;
    private DateTime startedAt = DateTime.MinValue;
    private DateTime stoppedAt = DateTime.MinValue;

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
        stoppedAt = DateTime.UtcNow;
        probe.Stop();
    }

    public LatencySnapshot Snapshot()
    {
        if (!IsMeasuring)
        {
            // The last reading stays visible after Stop, so the numbers he was looking at do not
            // vanish when he presses the button.
            return new LatencySnapshot(lastDpc, probe.Current, probe.State, LatencyVerdictKind.Unknown, false, startedAt, stoppedAt);
        }

        if (DateTime.UtcNow - readAt >= CounterInterval)
        {
            lastDpc = counters.Read();
            readAt = DateTime.UtcNow;
        }

        var delay = probe.Current;
        var state = probe.State;
        var verdict = Judge(lastDpc, delay, state);
        return new LatencySnapshot(lastDpc, delay, state, verdict, true, startedAt, DateTime.MinValue);
    }

    /// <summary>
    /// The plain reading of the numbers. The thresholds are ours and they are simple on
    /// purpose: what matters is whether a thread was held up long enough for a person to see.
    /// </summary>
    private static LatencyVerdictKind Judge(DpcReading dpc, SchedulingDelay delay, ProbeState state)
    {
        // No samples, or a run where a 1 ms wait was not really 1 ms, is not a quiet machine.
        if (!delay.HasSamples) return LatencyVerdictKind.Unknown;
        if (!state.TimerResolutionRaised) return LatencyVerdictKind.Unknown;

        var share = dpc.HasShare ? dpc.Share : 0;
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
