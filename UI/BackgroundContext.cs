using GameLagDoctor.Core;
using GameLagDoctor.Core.Formatting;
using GameLagDoctor.Services;

namespace GameLagDoctor.UI;

/// <summary>
/// Background mode: no window at all, a tray icon, and the same watcher the main window runs.
/// It is a per-user agent, not a Windows service: it has to run inside the signed-in session to
/// raise a game's priority and to draw the overlay, and a service running as SYSTEM could do
/// neither. Started by the start-with-Windows entry with the --background argument.
/// </summary>
public sealed class BackgroundContext : ApplicationContext
{
    private readonly AppServices services = AppServices.Current;
    private readonly NotifyIcon tray;
    private readonly System.Windows.Forms.Timer watch = new() { Interval = 3000 };
    private readonly Control marshal = new();
    private MainForm? window;
    private bool overlayOpenedForGame;

    public BackgroundContext()
    {
        marshal.CreateControl();
        tray = TrayHost.Ensure(BuildMenu());
        tray.DoubleClick += (_, _) => OpenWindow();
        OverlayHost.Current.EnsureCreated();
        OverlayHost.Current.StateChanged += UpdateMenuText;
        watch.Tick += (_, _) => Tick();
        watch.Start();
        UpdateMenuText();
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem(S.BackgroundOpenWindow, null, (_, _) => OpenWindow()));
        menu.Items.Add(new ToolStripMenuItem(S.OverlayShow, null, (_, _) => OverlayHost.Current.Toggle()) { Name = "overlay" });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(S.BackgroundExit, null, (_, _) => Exit()));
        return menu;
    }

    private static void Show(string body, string? title = null) => TrayHost.Show(title ?? "GameLagDoctor", body);

    private void UpdateMenuText()
    {
        try
        {
            if (tray.ContextMenuStrip?.Items["overlay"] is ToolStripMenuItem item)
                item.Text = OverlayHost.Current.IsVisible ? S.OverlayHide : S.OverlayShow;
        }
        catch { }
    }

    /// <summary>
    /// The watcher's one pass. Preparing a game and stopping a session both run powercfg, sc.exe
    /// and bcdedit, which took seconds on the thread that also owns the tray icon; the work runs on
    /// a task and the visible parts are marshalled back, so the tray never goes unresponsive.
    /// </summary>
    private void Tick()
    {
        if (Interlocked.Exchange(ref ticking, 1) == 1) return;
        Task.Run(() =>
        {
            try { TickCore(); }
            catch (Exception error) { AppLog.Current.Warn("background tick failed: " + error.Message); }
            finally { Interlocked.Exchange(ref ticking, 0); }
        });
    }

    private int ticking;

    private void OnUiThread(Action action)
    {
        try
        {
            if (marshal.IsHandleCreated) marshal.BeginInvoke(action);
        }
        catch { }
    }

    private void TickCore()
    {
        try
        {
            if (services.AutoApply.Poll() is { } result)
            {
                OnUiThread(() => Show(Loc.Format(S.AutoApplyDone, result.Application)));
                if (result.Profile.ShowOverlay)
                {
                    OnUiThread(() =>
                    {
                        OverlayHost.Current.Show();
                        overlayOpenedForGame = true;
                    });
                }
            }
            if (services.Frames.TakeFallbackRequest())
                _ = Task.Run(() => services.Frames.StartFollowingEverything(out _, out _));
            switch (services.SessionTimer.Tick())
            {
                case SessionTimerEvent.Warning:
                    OnUiThread(() => Show(S.SessionEndingSoonBody, S.SessionEndingSoonTitle));
                    break;
                case SessionTimerEvent.Expired:
                    if (!services.SessionTimer.StopAutomatically)
                    {
                        OnUiThread(() => Show(S.SessionEndedBody, S.SessionEndedTitle));
                        break;
                    }
                    var left = services.SessionTimer.Stop();
                    OnUiThread(() => Show(left == 0 ? S.SessionEndedAutoBody : RestoreText.Remaining(left), S.SessionEndedTitle));
                    if (left > 0) AppLog.Current.Warn($"session timer: {left} settings could not be put back");
                    break;
            }
            if (services.AutoApply.CheckTargetExit(out var closed, out var remaining) && !string.IsNullOrWhiteSpace(closed))
            {
                if (remaining > 0) AppLog.Current.Warn($"session restore left {remaining} settings that could not be put back");
                if (overlayOpenedForGame)
                {
                    OnUiThread(OverlayHost.Current.Hide);
                    overlayOpenedForGame = false;
                }
                OnUiThread(() => Show(remaining == 0 ? Loc.Format(S.AutoApplyRestored, closed) : RestoreText.Remaining(remaining)));
            }
        }
        catch { /* the watcher must survive anything one tick throws */ }
    }

    /// <summary>Called from the single-instance signal thread when another launch asks for the window.</summary>
    public void RequestWindow() => OpenWindow();

    private void OpenWindow()
    {
        // The show signal arrives on a pool thread; window work has to happen on the UI thread.
        if (marshal.IsHandleCreated) marshal.BeginInvoke((Action)OpenWindowOnUiThread);
        else OpenWindowOnUiThread();
    }

    private void OpenWindowOnUiThread()
    {
        try
        {
            if (window is { IsDisposed: false })
            {
                window.Show();
                if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
                window.Activate();
                return;
            }
            window = new MainForm { HideOnClose = true };
            window.Show();
        }
        catch { }
    }

    /// <summary>Stops without restoring: another copy is restoring the journal itself.</summary>
    public void RequestExitWithoutRestore()
    {
        if (marshal.IsHandleCreated) marshal.BeginInvoke((Action)(() => Exit(restore: false)));
        else Exit(restore: false);
    }

    private void Exit(bool restore = true)
    {
        watch.Stop();
        watch.Dispose();
        TrayHost.Shutdown();
        try { services.Frames.Stop(); } catch { }
        try { services.Machine.Stop(); } catch { }
        if (restore)
        {
            try
            {
                var remaining = services.Performance.Restore();
                if (remaining > 0) AppLog.Current.Warn($"on exit, {remaining} settings could not be put back and stay in the journal");
            }
            catch { }
        }
        else AppLog.Current.Info("background copy stopped without restoring: another copy is putting the machine back");
        OverlayHost.Shutdown();
        ExitThread();
    }
}
