namespace GameLagDoctor.UI;

/// <summary>
/// One tray icon for the whole process. The window and the background watcher share it, so
/// opening the window from the tray never leaves a second icon behind, and a notification from
/// either of them comes from the same place.
/// </summary>
public static class TrayHost
{
    private static NotifyIcon? icon;

    /// <summary>The single icon, created on first use, with the watcher's menu when one is given.</summary>
    public static NotifyIcon Ensure(ContextMenuStrip? menu = null)
    {
        if (icon is null)
        {
            icon = new NotifyIcon { Icon = AppIcon.Load(), Visible = true, Text = "GameLagDoctor" };
        }
        if (menu is not null && !ReferenceEquals(icon.ContextMenuStrip, menu))
        {
            var replaced = icon.ContextMenuStrip;
            icon.ContextMenuStrip = menu;
            replaced?.Dispose();
        }
        return icon;
    }

    public static void Show(string title, string body, ToolTipIcon kind = ToolTipIcon.Info, int milliseconds = 6000)
    {
        try
        {
            var tray = Ensure();
            tray.BalloonTipTitle = title;
            tray.BalloonTipText = body;
            tray.BalloonTipIcon = kind;
            tray.ShowBalloonTip(milliseconds);
        }
        catch { /* a notification that cannot be shown must not take the app down */ }
    }

    public static void Shutdown()
    {
        try
        {
            if (icon is not null)
            {
                icon.Visible = false;
                var menu = icon.ContextMenuStrip;
                icon.ContextMenuStrip = null;
                icon.Dispose();
                menu?.Dispose();
            }
        }
        catch { }
        icon = null;
    }
}
