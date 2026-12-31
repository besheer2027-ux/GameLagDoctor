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

    /// <summary>
    /// Which saved games are running, in one pass over the process list.
    ///
    /// The page used to ask once per row, and each answer opened every process again, so a list
    /// of ten saved games walked the whole machine ten times on the thread that draws the
    /// window. The caller runs this on a task.
    /// </summary>
    public IReadOnlyDictionary<string, bool> RunningStates()
    {
        var states = new Dictionary<string, bool>(StringComparer.Ordinal);
        var wanted = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in document.Profiles)
        {
            var name = profile.MatchName;
            if (!string.IsNullOrWhiteSpace(name) && !wanted.ContainsKey(name)) wanted[name] = new List<int>();
        }
        if (wanted.Count == 0) return states;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == Environment.ProcessId) continue;
                if (wanted.TryGetValue(process.ProcessName, out var ids)) ids.Add(process.Id);
            }
            catch { }
            finally { process.Dispose(); }
        }

        foreach (var profile in document.Profiles)
        {
            var running = false;
            if (!string.IsNullOrWhiteSpace(profile.MatchName) && wanted.TryGetValue(profile.MatchName, out var ids))
            {
                foreach (var id in ids)
                {
                    // The path is only read for a process whose name already matches, so the
                    // expensive part is paid for the few candidates instead of every process.
                    string? path = null;
                    try
                    {
                        using var process = Process.GetProcessById(id);
                        path = process.MainModule?.FileName;
                    }
                    catch { }
                    if (profile.Matches(profile.MatchName, path)) { running = true; break; }
                }
            }
            states[profile.Id] = running;
        }
        return states;
    }
}
