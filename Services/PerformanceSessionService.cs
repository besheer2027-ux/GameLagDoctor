using System.Diagnostics;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Journal;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// Runs one temporary performance session: power plan, CPU priority, network tweaks and the GPU
/// preference. Everything it changes is in the journal, so Stop, the app exiting, or the next
/// launch after a crash puts the machine back.
/// </summary>
public sealed class PerformanceSessionService
{
    private readonly ChangeJournalService journal;
    private readonly PowerPlanService powerPlan;
    private readonly ProcessPriorityService priority;
    private readonly NetworkTuningService network;
    private readonly MaximumPerformanceService maximum;

    private int? targetProcessId;
    private long? targetStartedTicks;

    /// <summary>True while a session this app started is still running, so the UI can show its state.</summary>
    public bool IsActive => targetProcessId.HasValue;

    /// <summary>The app the session was started for, for the state line.</summary>
    public string? TargetName { get; private set; }

    public PerformanceSessionService(ChangeJournalService journal, PowerPlanService powerPlan, ProcessPriorityService priority, NetworkTuningService network, MaximumPerformanceService maximum)
    {
        this.journal = journal;
        this.powerPlan = powerPlan;
        this.priority = priority;
        this.network = network;
        this.maximum = maximum;
    }

    private DateTime? deadline;
    private bool warned;
    private bool expiryAnnounced;

    /// <summary>What the maximum-performance pass managed to apply on this machine, item by item.</summary>
    public MaximumPerformanceReport? LastMaximumPerformance { get; private set; }

    /// <summary>Time left in the session, or null when no timer was set.</summary>
    public TimeSpan? Remaining => deadline is DateTime end ? end - DateTime.UtcNow : null;

    public void SetTimer(TimeSpan? duration)
    {
        deadline = duration is { } span && span > TimeSpan.Zero ? DateTime.UtcNow + span : null;
        warned = false;
        expiryAnnounced = false;
    }

    /// <summary>True once, a few minutes before the end, so the warning is not repeated every second.</summary>
    public bool TakeWarning()
    {
        if (deadline is not DateTime end || warned) return false;
        if (end - DateTime.UtcNow > TimeSpan.FromMinutes(5)) return false;
        warned = true;
        return true;
    }

    /// <summary>True once, when the time is up.</summary>
    public bool TakeExpiry()
    {
        if (deadline is not DateTime end || expiryAnnounced) return false;
        if (DateTime.UtcNow < end) return false;
        expiryAnnounced = true;
        return true;
    }

    /// <summary>The process the running session belongs to, when the Live Monitor wants to follow it.</summary>
    public int? TargetProcessId => targetProcessId;

    /// <summary>Called at startup: adopts any session left behind by 1.9.1 and undoes a session that never ended cleanly.</summary>
    public void RestorePending()
    {
        journal.ImportLegacySnapshots();
        if (!journal.IsEmpty) Restore();
    }

    public void EnableBestPerformance() => powerPlan.EnableBestPerformance();

    public int? CurrentCoreLimit() => powerPlan.CurrentCoreLimit();

    public void SetCoreLimit(int? cores) => powerPlan.SetCoreLimit(cores);

    public void ApplyCpuScheduling() => powerPlan.ApplyCpuScheduling();

    public void RestoreCpuSchedulingNow() => powerPlan.RestoreCpuSchedulingNow();

    public IReadOnlyList<OperationMessage> Apply(ProcessInfoItem target, bool preferGpu = true, TimeSpan? duration = null)
    {
        var messages = new List<OperationMessage>();
        SetTimer(duration);
        targetProcessId = target.Id;
        TargetName = target.Name;
        try
        {
            using var process = Process.GetProcessById(target.Id);
            targetStartedTicks = process.StartTime.ToUniversalTime().Ticks;
        }
        catch { targetStartedTicks = null; }

        messages.AddRange(priority.Raise(target));

        try { messages.AddRange(network.Apply(target.Path, true, true, true, true, true)); }
        catch (Exception ex) { messages.Add(new OperationMessage(nameof(S.NetworkTuningWasSkipped), ex.Message)); }

        if (preferGpu && priority.PreferHighPerformanceGpu(target.Path) is { } gpuMessage) messages.Add(gpuMessage);

        try { LastMaximumPerformance = maximum.Apply(); }
        catch { LastMaximumPerformance = null; }

        return messages;
    }

    /// <summary>Undoes everything the session changed.</summary>
    public void Restore()
    {
        journal.RestoreAll();
        targetProcessId = null;
        targetStartedTicks = null;
        TargetName = null;
        deadline = null;
        warned = false;
        expiryAnnounced = false;
    }

    /// <summary>True when the game closed on its own and the settings were put back.</summary>
    public bool CheckTargetExited()
    {
        if (targetProcessId is not int processId || targetStartedTicks is not long started) return false;
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.StartTime.ToUniversalTime().Ticks != started && RestoreAndReport();
        }
        catch (ArgumentException) { return RestoreAndReport(); }
        catch { return false; }
    }

    private bool RestoreAndReport()
    {
        Restore();
        return true;
    }
}
