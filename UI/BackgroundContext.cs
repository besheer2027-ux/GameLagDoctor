using GameLagDoctor.Core;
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
        tray = new NotifyIcon
        {
            Icon = AppIcon.Load(),
            Visible = true,
            Text = "GameLagDoctor",
            ContextMenuStrip = BuildMenu()
        };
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

    private void UpdateMenuText()
    {
        try
        {
            if (tray.ContextMenuStrip?.Items["overlay"] is ToolStripMenuItem item)
                item.Text = OverlayHost.Current.IsVisible ? S.OverlayHide : S.OverlayShow;
        }
        catch { }
    }

    private void Tick()
    {
        try
        {
            if (services.AutoApply.Poll() is { } result)
            {
                tray.BalloonTipTitle = "GameLagDoctor";
                tray.BalloonTipText = Loc.Format(S.AutoApplyDone, result.Application);
                tray.BalloonTipIcon = ToolTipIcon.Info;
                tray.ShowBalloonTip(6000);
                if (result.Profile.ShowOverlay)
                {
                    OverlayHost.Current.Show();
                    overlayOpenedForGame = true;
                }
            }
            if (services.AutoApply.CheckTargetExit(out var closed) && !string.IsNullOrWhiteSpace(closed))
            {
                if (overlayOpenedForGame)
                {
                    OverlayHost.Current.Hide();
                    overlayOpenedForGame = false;
                }
                tray.BalloonTipTitle = "GameLagDoctor";
                tray.BalloonTipText = Loc.Format(S.AutoApplyRestored, closed);
                tray.BalloonTipIcon = ToolTipIcon.Info;
                tray.ShowBalloonTip(6000);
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

    private void Exit()
    {
        watch.Stop();
        watch.Dispose();
        tray.Visible = false;
        tray.Dispose();
        try { services.Frames.Stop(); } catch { }
        try { services.Machine.Stop(); } catch { }
        try { services.Performance.Restore(); } catch { }
        OverlayHost.Shutdown();
        ExitThread();
    }
}
