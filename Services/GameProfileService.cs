using System.Diagnostics;
using System.Text.Json;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// The saved games, the master auto-apply switch, and the match between a saved game and what
/// is actually running. It only reads: applying a profile goes through the same
/// PerformanceSessionService path as a session he starts by hand, so it is journalled the same way.
/// </summary>
public sealed class GameProfileService
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string path;
    private Document document = new();

    public GameProfileService(string path)
    {
        this.path = path;
        Load();
    }

    private sealed class Document
    {
        public bool AutoApply { get; set; } = true;
        public List<GameProfile> Profiles { get; set; } = new();
    }

    public IReadOnlyList<GameProfile> Profiles => document.Profiles;

    /// <summary>The master switch: with this off nothing is applied without him asking.</summary>
    public bool AutoApply
    {
        get => document.AutoApply;
        set
        {
            if (document.AutoApply == value) return;
            document.AutoApply = value;
            Save();
        }
    }

    public void Load()
    {
        try
        {
            if (!File.Exists(path)) return;
            var loaded = JsonSerializer.Deserialize<Document>(File.ReadAllText(path), Json);
            if (loaded is null) return;
            document = loaded;
            document.Profiles ??= new List<GameProfile>();
        }
        catch { document = new Document(); }
    }

    public void Save()
    {
        try
        {
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(document, Json));
            File.Move(temp, path, true);
        }
        catch { /* losing a profile edit must not take the app down */ }
    }

    /// <summary>Adds the app as a profile, or returns the profile that already covers it.</summary>
    public GameProfile Add(ProcessInfoItem app)
    {
        var existing = document.Profiles.FirstOrDefault(profile => profile.Matches(app.Name, app.Path));
        if (existing is not null) return existing;
        var profile = new GameProfile
        {
            Name = app.Name,
            ProcessName = app.Name,
            ExecutablePath = app.Path ?? string.Empty
        };
        document.Profiles.Add(profile);
        Save();
        return profile;
    }

    public bool Remove(string id)
    {
        var removed = document.Profiles.RemoveAll(profile => profile.Id == id) > 0;
        if (removed) Save();
        return removed;
    }

    public GameProfile? Find(string id) => document.Profiles.FirstOrDefault(profile => profile.Id == id);

    /// <summary>Replaces a profile in place, so its position in the list is kept.</summary>
    public void Update(GameProfile profile)
    {
        var index = document.Profiles.FindIndex(existing => existing.Id == profile.Id);
        if (index < 0) return;
        document.Profiles[index] = profile;
        Save();
    }

    /// <summary>The first saved game that is running and set to apply automatically, if any.</summary>
    public (GameProfile Profile, ProcessInfoItem App)? FindRunning()
    {
        foreach (var profile in document.Profiles)
        {
            if (!profile.AutoApply) continue;
            if (FindProcess(profile) is { } app) return (profile, app);
        }
        return null;
    }

    /// <summary>The running process behind one profile, or null when it is not running.</summary>
    public ProcessInfoItem? FindProcess(GameProfile profile)
    {
        var name = profile.MatchName;
        if (string.IsNullOrWhiteSpace(name)) return null;
        try
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                try
                {
                    if (process.HasExited || process.Id == Environment.ProcessId) continue;
                    string? path = null;
                    try { path = process.MainModule?.FileName; } catch { /* a protected process hides its path */ }
                    if (!profile.Matches(process.ProcessName, path)) continue;
                    return new ProcessInfoItem(
                        process.Id,
                        process.ProcessName,
                        path ?? (string.IsNullOrWhiteSpace(profile.ExecutablePath) ? null : profile.ExecutablePath),
                        process.WorkingSet64 / 1048576.0);
                }
                catch { }
                finally { process.Dispose(); }
            }
        }
        catch { }
        return null;
    }

    public bool IsRunning(GameProfile profile) => FindProcess(profile) is not null;
}
