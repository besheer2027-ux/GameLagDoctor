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
    /// True when this profile describes the given running process. The executable name has to
    /// match, and when both sides know a path it has to match too, so two games that ship the same
    /// executable name in different folders stay separate profiles. When one side has no readable
    /// path the name is all there is to go on. A game that moves to a different folder therefore
    /// needs its profile added again; the alternative would silently merge two different games.
    /// </summary>
    public bool Matches(string? processName, string? path)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        if (!string.Equals(MatchName, processName, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(ExecutablePath) && !string.IsNullOrWhiteSpace(path))
            return string.Equals(ExecutablePath, path, StringComparison.OrdinalIgnoreCase);
        return true;
    }
}
