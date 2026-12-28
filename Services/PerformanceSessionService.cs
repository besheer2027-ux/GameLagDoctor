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
    private string? activeSession;

    /// <summary>
    /// One session change at a time. A Stop pressed while a Start was still applying restored half
    /// a session and left the rest of it tagged with no session, so a later restore never matched it.
    /// </summary>
    private readonly SemaphoreSlim sessionGate = new(1, 1);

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

    /// <summary>
    /// Called once at startup, before either window exists: adopts any session left behind by
    /// 1.9.1 and undoes a session that never ended cleanly. Returns how many settings could not be
    /// put back, so the caller can say so instead of claiming success.
    /// </summary>
    public int RestorePending()
    {
        journal.ImportLegacySnapshots();
        if (journal.IsEmpty) return 0;
        // A boot entry is not a session change: the processor limit he set is meant to survive a
        // restart, so it is only undone by an explicit --restore-all or by the app's own undo.
        journal.RestoreAllExcept(ChangeKind.BootEntry);
        return journal.Count;
    }

    /// <summary>Settings still in the journal, meaning they are applied or could not be put back.</summary>
    public int PendingChanges => journal.Count;

    /// <summary>
    /// Puts back everything the journal holds, boot entry included. This is what the uninstaller
    /// runs: the app is about to disappear, so nothing may be left applied.
    /// </summary>
    public int RestoreEverything()
    {
        sessionGate.Wait();
        try
        {
            journal.ImportLegacySnapshots();
            journal.RestoreAll();
            LastRestoreRemaining = journal.Count;
            return LastRestoreRemaining;
        }
        finally { sessionGate.Release(); }
    }

    /// <summary>Switches to a high-performance plan. False when this machine has none to switch to.</summary>
    public bool EnableBestPerformance() => powerPlan.EnableBestPerformance();

    /// <summary>
    /// Starts a session properly, in the only order that works: the session begins first, so the
    /// power plan and everything after it are recorded against it, then the plan is switched and the
    /// target prepared. A caller that switched the plan before beginning a session left the plan
    /// outside it, and the plan then survived the restore.
    /// </summary>
    public IReadOnlyList<OperationMessage> Start(ProcessInfoItem target, bool preferGpu = true, TimeSpan? duration = null)
    {
        sessionGate.Wait();
        try
        {
            BeginSession();
            try
            {
                // Read the previous power values before the plan is switched. The plan a session
                // switches to has no per-plan values of its own yet, so reading after the switch
                // recorded the new plan's numbers (or nothing at all) as "previous", and a plan with
                // nothing to read made every setting look unreadable and skipped it.
                try { maximum.SnapshotPowerSettings(); } catch { }
                var planApplied = false;
                try { planApplied = EnableBestPerformance(); } catch { }
                return Apply(target, preferGpu, duration, planApplied);
            }
            finally { journal.ActiveSession = null; }
        }
        finally { sessionGate.Release(); }
    }

    /// <summary>Opens a session id and stamps every entry recorded from now on with it.</summary>
    public void BeginSession()
    {
        if (activeSession is not null) return;
        activeSession = "session-" + Guid.NewGuid().ToString("n");
        journal.ActiveSession = activeSession;
    }

    public int? CurrentCoreLimit() => powerPlan.CurrentCoreLimit();

    public void SetCoreLimit(int? cores) => powerPlan.SetCoreLimit(cores);

    public void ApplyCpuScheduling() => powerPlan.ApplyCpuScheduling();

    public void RestoreCpuSchedulingNow() => powerPlan.RestoreCpuSchedulingNow();

    public IReadOnlyList<OperationMessage> Apply(ProcessInfoItem target, bool preferGpu = true, TimeSpan? duration = null, bool powerPlanApplied = false)
    {
        var messages = new List<OperationMessage>();
        SetTimer(duration);
        targetProcessId = target.Id;
        TargetName = target.Name;
        // Everything recorded from here to the end of the apply belongs to this session.
        BeginSession();
        try { return ApplyCore(target, preferGpu, messages, powerPlanApplied); }
        finally { journal.ActiveSession = null; }
    }

    private IReadOnlyList<OperationMessage> ApplyCore(ProcessInfoItem target, bool preferGpu, List<OperationMessage> messages, bool powerPlanApplied)
    {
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

        try { LastMaximumPerformance = maximum.Apply(powerPlanApplied); }
        catch { LastMaximumPerformance = null; }

        return messages;
    }

    /// <summary>
    /// Undoes what this session changed, and only that: a core limit or a paused service he applied
    /// by hand is not part of the session and is left alone. Returns how many settings could not be
    /// put back.
    /// </summary>
    public int Restore()
    {
        // Waits for an in-flight start to finish, so a restore never runs through the middle of one.
        sessionGate.Wait();
        try { return RestoreCore(); }
        finally { sessionGate.Release(); }
    }

    private int RestoreCore()
    {
        var failed = activeSession is not null ? journal.RestoreSession(activeSession) : journal.RestoreAll();
        activeSession = null;
        journal.ActiveSession = null;
        targetProcessId = null;
        targetStartedTicks = null;
        TargetName = null;
        deadline = null;
        warned = false;
        expiryAnnounced = false;
        LastRestoreRemaining = failed;
        return failed;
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

    /// <summary>How many settings were left in the journal by the last restore.</summary>
    public int LastRestoreRemaining { get; private set; }
}
