using System.Threading;

namespace GameLagDoctor.Core;

/// <summary>
/// One copy of the app per user at a time. The background watcher owns the first copy; a second
/// launch signals it to show its window instead of starting a second watcher that would apply the
/// same profile twice and journal the same changes twice.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\GameLagDoctor.SingleInstance";
    private const string ShowEventName = @"Local\GameLagDoctor.ShowWindow";
    private const string ExitEventName = @"Local\GameLagDoctor.Exit";

    private readonly Mutex mutex;
    private readonly EventWaitHandle showEvent;
    private readonly EventWaitHandle exitEvent;
    private bool owns;

    public SingleInstance()
    {
        mutex = new Mutex(true, MutexName, out var created);
        owns = created;
        showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
    }

    /// <summary>True for the copy that should run.</summary>
    public bool IsFirst => owns;

    /// <summary>Asks the copy that is already running to show its window. Does nothing when there is none.</summary>
    public static void SignalExisting()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(ShowEventName, out var handle)) return;
            using (handle) handle.Set();
        }
        catch { }
    }

    /// <summary>Asks the copy that is already running to stop without restoring anything.</summary>
    public static void SignalExit()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(ExitEventName, out var handle)) return;
            using (handle) handle.Set();
        }
        catch { }
    }

    /// <summary>
    /// Waits for the running copy to let go of the mutex, then takes it. Used before a restore, so
    /// two processes never work from their own copy of the same journal.
    /// </summary>
    public bool TryTakeOver(TimeSpan timeout)
    {
        if (owns) return true;
        try
        {
            if (mutex.WaitOne(timeout)) { owns = true; return true; }
            return false;
        }
        catch (AbandonedMutexException) { owns = true; return true; }
        catch { return false; }
    }

    /// <summary>
    /// Runs <paramref name="onShow"/> and <paramref name="onExit"/> on a pool thread when another
    /// launch asks for the window or asks this copy to stop.
    /// </summary>
    public void Listen(Action onShow, Action? onExit = null)
    {
        var thread = new Thread(() =>
        {
            var handles = new WaitHandle[] { showEvent, exitEvent };
            while (true)
            {
                int signalled;
                try { signalled = WaitHandle.WaitAny(handles); }
                catch (ObjectDisposedException) { return; }
                catch { return; }
                try
                {
                    if (signalled == 0) onShow();
                    else if (signalled == 1) onExit?.Invoke();
                }
                catch { }
            }
        })
        { IsBackground = true, Name = "GameLagDoctor signals" };
        thread.Start();
    }

    /// <summary>Kept for the single-purpose call site: shows the window when another launch asks.</summary>
    public void ListenForShow(Action onShow) => Listen(onShow);

    public void Dispose()
    {
        try { if (owns) mutex.ReleaseMutex(); } catch { }
        owns = false;
        mutex.Dispose();
        showEvent.Dispose();
        exitEvent.Dispose();
    }
}
