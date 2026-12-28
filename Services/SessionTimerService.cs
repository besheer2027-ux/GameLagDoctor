using GameLagDoctor.Core;

namespace GameLagDoctor.Services;

public enum SessionTimerEvent { None, Warning, Expired }

/// <summary>
/// The session clock, in one place both hosts tick: the window while it is open, and the
/// background watcher when the app started with Windows. Without this a session started in the
/// background could run past its deadline with no warning and no automatic stop, because the only
/// clock lived on a page that was not open.
/// </summary>
public sealed class SessionTimerService
{
    private readonly PerformanceSessionService performance;
    private readonly AppSettings settings;

    public SessionTimerService(PerformanceSessionService performance, AppSettings settings)
    {
        this.performance = performance;
        this.settings = settings;
    }

    /// <summary>His choice, kept in the same per-user settings as the language and theme.</summary>
    public bool StopAutomatically
    {
        get => settings.StopSessionAutomatically;
        set => settings.StopSessionAutomatically = value;
    }

    /// <summary>Called about once a second by whichever host is running.</summary>
    public SessionTimerEvent Tick()
    {
        if (!performance.IsActive) return SessionTimerEvent.None;
        if (performance.TakeWarning()) return SessionTimerEvent.Warning;
        if (performance.TakeExpiry()) return SessionTimerEvent.Expired;
        return SessionTimerEvent.None;
    }

    /// <summary>Stops the session now. Returns how many settings could not be put back.</summary>
    public int Stop()
    {
        performance.SetTimer(null);
        return performance.Restore();
    }
}
