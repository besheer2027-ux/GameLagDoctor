namespace GameLagDoctor.Core;

/// <summary>Every file this app writes, in one place.</summary>
public static class AppPaths
{
    /// <summary>
    /// Where the app keeps everything. GLD_DATA_DIR moves it, which is how the self-test runs
    /// against a throwaway folder instead of his real journal and settings.
    /// </summary>
    public static string LocalFolder { get; } =
        Environment.GetEnvironmentVariable("GLD_DATA_DIR") is { Length: > 0 } overrideFolder
            ? overrideFolder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameLagDoctor");

    public static string JournalFile => Path.Combine(LocalFolder, "journal.json");

    /// <summary>Daily logs and crash reports, so a problem he reports can be read afterwards.</summary>
    public static string LogsFolder => Path.Combine(LocalFolder, "logs");
    public static string AiKeyFile => Path.Combine(LocalFolder, "ai-key.bin");
    public static string AiUsageFile => Path.Combine(LocalFolder, "ai-usage.json");

    /// <summary>The saved games and the master auto-apply switch.</summary>
    public static string ProfilesFile => Path.Combine(LocalFolder, "profiles.json");

    /// <summary>Where the overlay sits, how big it is and which numbers it shows.</summary>
    public static string OverlayFile => Path.Combine(LocalFolder, "overlay.json");

    /// <summary>Snapshots written by 1.9.1 and earlier; imported once at startup.</summary>
    public static string LegacyPerformanceSnapshot => Path.Combine(LocalFolder, "pending-performance.json");
    public static string LegacyNetworkSnapshot => Path.Combine(LocalFolder, "pending-network.json");

    public static void EnsureLocalFolder() => Directory.CreateDirectory(LocalFolder);
}
