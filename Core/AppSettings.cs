using GameLagDoctor.Infrastructure;
using Microsoft.Win32;

namespace GameLagDoctor.Core;

/// <summary>Per-user preferences, kept in the same registry keys 1.9.1 used so upgrades keep them.</summary>
public sealed class AppSettings
{
    private const string Root = @"Software\GameLagDoctor";

    private readonly IRegistryStore registry;
    public AppSettings(IRegistryStore registry) => this.registry = registry;

    public bool IsEnglish
    {
        get => registry.ReadString(RegistryHive.CurrentUser, Root, "Language") != "ar-EG";
        set => registry.WriteString(RegistryHive.CurrentUser, Root, "Language", value ? "en-US" : "ar-EG");
    }

    /// <summary>Whether a session stops itself when its timer ends. Read by the background watcher too.</summary>
    public bool StopSessionAutomatically
    {
        get => registry.ReadString(RegistryHive.CurrentUser, Root, "StopAutomatically") != "no";
        set => registry.WriteString(RegistryHive.CurrentUser, Root, "StopAutomatically", value ? "yes" : "no");
    }

    public string Theme
    {
        get => registry.ReadString(RegistryHive.CurrentUser, Root, "Theme") ?? "dark";
        set => registry.WriteString(RegistryHive.CurrentUser, Root, "Theme", value);
    }

    public string WhatsAppNumber
    {
        get
        {
            var saved = registry.ReadString(RegistryHive.CurrentUser, Root, "WhatsApp");
            if (!string.IsNullOrWhiteSpace(saved)) return Digits(saved!);
            return Digits(Environment.GetEnvironmentVariable("GAME_LAG_DOCTOR_WHATSAPP") ?? string.Empty);
        }
        set => registry.WriteString(RegistryHive.CurrentUser, Root, "WhatsApp", Digits(value));
    }

    private static string Digits(string value) => new(value.Where(char.IsDigit).ToArray());
}
