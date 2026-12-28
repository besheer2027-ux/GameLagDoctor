using GameLagDoctor.Core;
using GameLagDoctor.Services;

namespace GameLagDoctor.UI;

/// <summary>
/// Owns the overlay for the whole process: one panel, one pair of hotkeys, one saved position
/// per monitor. It repaints on its own slow timer and only when the window is on screen, so a
/// hidden overlay costs nothing and a visible one costs four repaints a second, not sixty.
/// </summary>
public sealed class OverlayService : IDisposable
{
    private readonly FrameCaptureService frames;
    private readonly string settingsPath;
    private readonly OverlaySettings settings;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 400 };

    private OverlayForm? form;
    private bool disposed;
    private bool positionDirty;

    public OverlayService(FrameCaptureService frames, string settingsPath)
    {
        this.frames = frames;
        this.settingsPath = settingsPath;
        settings = OverlaySettings.Load(settingsPath);
        timer.Tick += (_, _) => Refresh();
        // A resolution or monitor change moves the panel's monitor out from under it.
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        if (form is not { IsDisposed: false } overlay) return;
        try
        {
            if (overlay.InvokeRequired) overlay.BeginInvoke((Action)(() => RePlace(overlay)));
            else RePlace(overlay);
        }
        catch { }
    }

    private void RePlace(OverlayForm overlay)
    {
        if (!overlay.Visible) return;
        PlaceOnItsScreen(overlay);
        Refresh();
        StateChanged?.Invoke();
    }

    public OverlaySettings Settings => settings;

    /// <summary>
    /// Creates the panel and registers its hotkeys without showing it, so Ctrl+Alt+O works from
    /// the first moment even if the overlay has never been opened.
    /// </summary>
    public void EnsureCreated()
    {
        if (disposed) return;
        var overlay = EnsureForm();
        _ = overlay.Handle;
        // The overlay was on when the app last closed: bring it back the way he left it.
        if (settings.Visible) Show();
    }

    public bool IsVisible => form is { IsDisposed: false, Visible: true };

    /// <summary>False when another program already owns Ctrl+Alt+O or Ctrl+Alt+M.</summary>
    public bool HotkeysRegistered => form is { IsDisposed: false } overlay && overlay.HotkeysRegistered;

    /// <summary>Raised when the panel is shown, hidden, unlocked or moved, so a page can refresh its state line.</summary>
    public event Action? StateChanged;

    /// <summary>The monitor the panel is on, by device name.</summary>
    public string? CurrentScreen => form is { IsDisposed: false } overlay ? ScreenName(overlay.Location) : settings.Screen;

    private OverlayForm EnsureForm()
    {
        if (form is { IsDisposed: false }) return form;
        var overlay = new OverlayForm();
        overlay.ShowHideRequested += Toggle;
        overlay.LockToggleRequested += ToggleLock;
        overlay.PositionChanged += position =>
        {
            // A drag raises this for every pixel; remember it now and write it once it settles.
            settings.RememberPosition(ScreenName(position), position);
            positionDirty = true;
        };
        overlay.ApplyScale(settings.Scale);
        overlay.ApplyOpacity(settings.OpacityPercent);
        overlay.SetLocked(settings.Locked);
        form = overlay;
        return overlay;
    }

    public void Show()
    {
        if (disposed) return;
        if (!settings.HasAnyMetric) settings.ShowFps = true;
        var overlay = EnsureForm();
        settings.Visible = true;
        PlaceOnItsScreen(overlay);
        overlay.ApplyScale(settings.Scale);
        overlay.ApplyOpacity(settings.OpacityPercent);
        overlay.SetLocked(settings.Locked);
        overlay.Show();
        overlay.TopMost = true;
        Refresh();
        timer.Start();
        settings.Save(settingsPath);
        StateChanged?.Invoke();
    }

    public void Hide()
    {
        timer.Stop();
        settings.Visible = false;
        if (form is { IsDisposed: false } overlay)
        {
            overlay.Hide();
            settings.RememberPosition(ScreenName(overlay.Location), overlay.Location);
        }
        settings.Save(settingsPath);
        StateChanged?.Invoke();
    }

    public void Toggle()
    {
        if (IsVisible) Hide();
        else Show();
    }

    /// <summary>Unlocks the panel so it can be dragged, and locks it again on the next press.</summary>
    public void ToggleLock()
    {
        settings.Locked = !settings.Locked;
        if (form is { IsDisposed: false } overlay) overlay.SetLocked(settings.Locked);
        settings.Save(settingsPath);
        StateChanged?.Invoke();
    }

    public void ApplyScale(float scale)
    {
        settings.Scale = scale;
        if (form is { IsDisposed: false } overlay) overlay.ApplyScale(scale);
        settings.Save(settingsPath);
        StateChanged?.Invoke();
    }

    public void ApplyOpacity(int percent)
    {
        settings.OpacityPercent = percent;
        if (form is { IsDisposed: false } overlay) overlay.ApplyOpacity(percent);
        settings.Save(settingsPath);
        StateChanged?.Invoke();
    }

    /// <summary>Called after a metric checkbox changes, so the panel follows immediately.</summary>
    public void ApplyMetrics()
    {
        settings.Save(settingsPath);
        Refresh();
        StateChanged?.Invoke();
    }

    /// <summary>Draws one frame of numbers now, if the panel is on screen.</summary>
    public void Refresh()
    {
        if (form is not { IsDisposed: false } overlay || !overlay.Visible) return;
        if (positionDirty)
        {
            positionDirty = false;
            settings.Save(settingsPath);
            StateChanged?.Invoke();
        }
        try { overlay.Render(BuildContent()); }
        catch { /* a failed repaint must never take the game or the app down */ }
    }

    private OverlayContent BuildContent()
    {
        var snapshot = frames.Snapshot();
        var capturing = snapshot.IsCapturing;
        var stats = snapshot.Frames;
        // A number is only shown when the capture is running and frames are still arriving;
        // a stopped capture or a silent feed leaves a dash, never a stale figure.
        var hasData = capturing && stats.HasFrames && snapshot.SecondsSinceLastFrame <= 1.5;

        var headline = settings.ShowFps ? (hasData ? stats.SmoothedFps.ToString("0") : S.NoReadingYet) : string.Empty;
        var rows = new List<OverlayRow>();
        if (settings.ShowOnePercentLow)
            rows.Add(new OverlayRow(S.OverlayOnePercentLow, hasData ? Loc.Format(S.FpsValue, stats.OnePercentLowFps) : S.NoReadingYet));
        if (settings.ShowFrameTime)
            rows.Add(new OverlayRow(S.OverlayFrameTime, hasData ? Loc.Format(S.MillisecondsValue, stats.AverageFrameTimeMs) : S.NoReadingYet));
        if (settings.ShowWorstFrame)
            rows.Add(new OverlayRow(S.OverlayWorstFrame, hasData ? Loc.Format(S.MillisecondsValue, stats.WorstFrameTimeMs) : S.NoReadingYet));

        string? note = null;
        if (!capturing) note = S.OverlayNoCapture;
        else if (!hasData) note = S.WaitingForData;

        return new OverlayContent(snapshot.Application, headline, S.OverlayFpsLabel, rows, note);
    }

    /// <summary>
    /// Puts the panel back where it was on the monitor it was last on. A monitor that is no
    /// longer connected falls back to the primary one, and the position is clamped inside the
    /// working area so the panel can never end up off screen.
    /// </summary>
    private void PlaceOnItsScreen(OverlayForm overlay)
    {
        var screens = Screen.AllScreens;
        var screen = screens.FirstOrDefault(candidate => string.Equals(candidate.DeviceName, settings.Screen, StringComparison.OrdinalIgnoreCase))
                     ?? Screen.PrimaryScreen
                     ?? screens.FirstOrDefault();
        if (screen is null) return;
        var remembered = settings.PositionFor(screen.DeviceName) ?? new Point(settings.X, settings.Y);
        var area = screen.WorkingArea;
        var x = Math.Clamp(remembered.X, area.Left, Math.Max(area.Left, area.Right - overlay.Width));
        var y = Math.Clamp(remembered.Y, area.Top, Math.Max(area.Top, area.Bottom - overlay.Height));
        overlay.Location = new Point(x, y);
    }

    private static string? ScreenName(Point location)
    {
        try { return Screen.FromPoint(location).DeviceName; }
        catch { return null; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        timer.Dispose();
        try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged; } catch { }
        try { form?.Dispose(); } catch { }
        form = null;
    }
}

/// <summary>One overlay per process, so the window and the background watcher never draw two panels.</summary>
public static class OverlayHost
{
    private static OverlayService? current;

    public static OverlayService Current =>
        current ??= new OverlayService(AppServices.Current.Frames, AppPaths.OverlayFile);

    public static void Shutdown()
    {
        current?.Dispose();
        current = null;
    }
}
