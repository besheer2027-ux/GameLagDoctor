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

    private readonly Mutex mutex;
    private readonly EventWaitHandle showEvent;
    private bool owns;

    public SingleInstance()
    {
        mutex = new Mutex(true, MutexName, out var created);
        owns = created;
        showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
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

    /// <summary>Runs <paramref name="onShow"/> on a pool thread whenever another launch asks for the window.</summary>
    public void ListenForShow(Action onShow)
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    if (!showEvent.WaitOne()) continue;
                    onShow();
                }
                catch (ObjectDisposedException) { return; }
                catch { }
            }
        })
        { IsBackground = true, Name = "GameLagDoctor show signal" };
        thread.Start();
    }

    public void Dispose()
    {
        try { if (owns) mutex.ReleaseMutex(); } catch { }
        owns = false;
        mutex.Dispose();
        showEvent.Dispose();
    }
}
