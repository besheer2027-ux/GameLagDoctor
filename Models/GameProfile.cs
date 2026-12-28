namespace GameLagDoctor.Models;

/// <summary>
/// One game the app recognises. The executable name is what the watcher matches against, so a
/// profile keeps working after the game updates or moves within its own folder.
/// </summary>
public sealed record GameProfile
{
    /// <summary>Stable id, so editing a profile does not lose its place in the list.</summary>
    public string Id { get; init; } = Guid.NewGuid().ToString("n");

    /// <summary>What he sees in the list, taken from the game's window title when it was added.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The process name without .exe, matched case-insensitively.</summary>
    public string ProcessName { get; init; } = string.Empty;

    /// <summary>The full path when it was readable. Used to tell two games with the same name apart.</summary>
    public string ExecutablePath { get; init; } = string.Empty;

    /// <summary>Prepare this game automatically when it starts.</summary>
    public bool AutoApply { get; init; } = true;

    /// <summary>Show the overlay while this game is running.</summary>
    public bool ShowOverlay { get; init; }

    /// <summary>Session length in minutes; null means no timer.</summary>
    public int? SessionMinutes { get; init; }

    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>The name the process is matched by, never empty for a profile that was saved properly.</summary>
    public string MatchName => !string.IsNullOrWhiteSpace(ProcessName)
        ? ProcessName
        : Path.GetFileNameWithoutExtension(ExecutablePath);

    /// <summary>
    /// True when this profile describes the given running process. It matches on the executable
    /// name, so a game that updates or moves inside its own folder keeps matching; the recorded
    /// path is used only to tell two running processes with the same name apart, never to reject a
    /// match on its own.
    /// </summary>
    public bool Matches(string? processName, string? path)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        if (string.Equals(MatchName, processName, StringComparison.OrdinalIgnoreCase)) return true;
        // A different name is only accepted when the paths point at the same file.
        return !string.IsNullOrWhiteSpace(ExecutablePath) && !string.IsNullOrWhiteSpace(path) &&
               string.Equals(ExecutablePath, path, StringComparison.OrdinalIgnoreCase);
    }
}
