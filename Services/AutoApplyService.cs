using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>What the watcher did when a saved game started.</summary>
public sealed record AutoApplyResult(GameProfile Profile, string Application, int ProcessId, IReadOnlyList<OperationMessage> Messages);

/// <summary>
/// Watches for the saved games and prepares one when it starts. Everything it applies goes
/// through the normal session path, so it lands in the journal and is put back when the game
/// closes, when the session timer ends, or when the app exits.
/// </summary>
public sealed class AutoApplyService
{
    private readonly GameProfileService profiles;
    private readonly PerformanceSessionService performance;
    private readonly FrameCaptureService frames;

    private bool captureStarted;
    private string? activeApplication;

    public AutoApplyService(GameProfileService profiles, PerformanceSessionService performance, FrameCaptureService frames)
    {
        this.profiles = profiles;
        this.performance = performance;
        this.frames = frames;
    }

    /// <summary>True while a game the watcher prepared is still running.</summary>
    public bool IsWatching => performance.IsActive;

    /// <summary>The game the watcher last prepared, for the state line.</summary>
    public string? ActiveApplication => activeApplication;

    /// <summary>
    /// Looks for a saved game that is running with auto-apply on, and prepares it once. Returns
    /// null when nothing new started, when the master switch is off, or when a session is already
    /// running - a second session on top of the first would journal the same change twice.
    /// </summary>
    public AutoApplyResult? Poll()
    {
        if (!profiles.AutoApply) return null;
        if (performance.IsActive) return null;
        if (profiles.FindRunning() is not { } found) return null;

        var (profile, app) = found;
        performance.EnableBestPerformance();
        var duration = profile.SessionMinutes is int minutes && minutes > 0 ? TimeSpan.FromMinutes(minutes) : (TimeSpan?)null;
        var messages = performance.Apply(app, preferGpu: true, duration);

        activeApplication = app.Name;
        captureStarted = false;
        // The overlay only has something to draw while frames are being captured, so a profile
        // with the overlay on starts the same capture the Live Monitor page would start.
        if (profile.ShowOverlay)
            captureStarted = frames.Start(app.Id, app.Name, out _, out _);

        Core.AppLog.Current.Info($"prepared {app.Name} (PID {app.Id}) from profile {profile.Name}");
        return new AutoApplyResult(profile, app.Name, app.Id, messages);
    }

    /// <summary>
    /// True once, when the game a session was started for has closed and the settings were put
    /// back. <paramref name="application"/> carries the name for the message.
    /// </summary>
    public bool CheckTargetExit(out string? application, out int remaining)
    {
        application = activeApplication;
        remaining = 0;
        if (!performance.IsActive) return false;
        if (!performance.CheckTargetExited()) return false;
        remaining = performance.LastRestoreRemaining;
        if (captureStarted)
        {
            try { frames.Stop(); } catch { }
            captureStarted = false;
        }
        activeApplication = null;
        return true;
    }
}
