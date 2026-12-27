namespace GameLagDoctor.UI;

/// <summary>The application icon, read from the embedded resource. Shared by the window and the tray.</summary>
public static class AppIcon
{
    public static Icon? Load()
    {
        try
        {
            using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("GameLagDoctor.app.ico");
            return stream is null ? null : new Icon(stream);
        }
        catch { return null; }
    }
}
