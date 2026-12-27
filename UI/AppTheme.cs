using GameLagDoctor.Core;
using GameLagDoctor.Services;

namespace GameLagDoctor.UI;

/// <summary>Dark, light and comfort palettes. The choice is saved and restored at startup.</summary>
internal static class AppTheme
{
    public enum ThemeMode { Dark, Light, Comfort }

    public static ThemeMode Mode { get; private set; } = ThemeMode.Dark;
    public static bool IsDark => Mode != ThemeMode.Light;

    public static void Load(string saved) => Mode = saved switch
    {
        "light" => ThemeMode.Light,
        "comfort" => ThemeMode.Comfort,
        _ => ThemeMode.Dark
    };

    public static void Cycle()
    {
        Mode = Mode switch { ThemeMode.Dark => ThemeMode.Light, ThemeMode.Light => ThemeMode.Comfort, _ => ThemeMode.Dark };
        AppServices.Current.Settings.Theme = Mode switch
        {
            ThemeMode.Light => "light",
            ThemeMode.Comfort => "comfort",
            _ => "dark"
        };
    }
}
