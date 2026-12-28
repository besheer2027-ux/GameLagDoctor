using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameLagDoctor.Core.Journal;

/// <summary>
/// The single record of every system change the app has made. It survives a crash or a
/// forced shutdown, so the next launch can put the machine back the way it was.
/// </summary>
public sealed class ChangeJournalService
{
    /// <summary>
    /// The order entries are undone in. It is the order 1.9.1 restored in, and it matters:
    /// the power plan is put back before the per-plan processor values are written into it,
    /// and the network values are undone last.
    /// </summary>
    private static readonly ChangeKind[] RestoreOrder =
    {
        ChangeKind.ProcessPriority,
        ChangeKind.GpuPreference,
        ChangeKind.PowerPlan,
        ChangeKind.ProcessorSetting,
        ChangeKind.PowerSetting,
        ChangeKind.BootEntry,
        ChangeKind.RegistryValue,
        ChangeKind.AppRegistry,
        ChangeKind.ServiceState,
        ChangeKind.AdapterPower,
        ChangeKind.QosPolicy
    };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private readonly object gate = new();
    private readonly string path;
    private readonly List<JournalEntry> entries = new();
    private readonly List<IChangeRestorer> restorers = new();

    /// <summary>
    /// Stamped onto every entry recorded while it is set. A session sets it for the length of its
    /// own apply, so its entries can be told apart from changes he made by hand.
    /// </summary>
    public string? ActiveSession { get; set; }

    public ChangeJournalService(string path)
    {
        this.path = path;
        Load();
    }

    public void Register(IChangeRestorer restorer)
    {
        lock (gate) if (!restorers.Contains(restorer)) restorers.Add(restorer);
    }

    public bool IsEmpty
    {
        get { lock (gate) return entries.Count == 0; }
    }

    public int Count
    {
        get { lock (gate) return entries.Count; }
    }

    public bool HasAny(params ChangeKind[] kinds)
    {
        lock (gate) return entries.Any(entry => kinds.Contains(entry.Kind));
    }

    /// <summary>Every entry, for the self-test and for diagnostics. A copy, not the live list.</summary>
    public IReadOnlyList<JournalEntry> Snapshot()
    {
        lock (gate) return entries.ToArray();
    }

    /// <summary>How many registered restorers claim a kind. Exactly one may, or nothing restores it.</summary>
    public int RestorerCount(ChangeKind kind)
    {
        lock (gate) return restorers.Count(restorer => restorer.Handles(kind));
    }

    /// <summary>
    /// The single restorer that claims a kind, or null when none or several do. The self-test calls
    /// one directly, because a restorer being registered is not the same as it restoring anything.
    /// </summary>
    public IChangeRestorer? RestorerFor(ChangeKind kind)
    {
        lock (gate)
        {
            var claimants = restorers.Where(restorer => restorer.Handles(kind)).ToArray();
            return claimants.Length == 1 ? claimants[0] : null;
        }
    }

    public IReadOnlyList<JournalEntry> Entries(params ChangeKind[] kinds)
    {
        lock (gate) return entries.Where(entry => kinds.Contains(entry.Kind)).ToArray();
    }

    public bool Contains(ChangeKind kind, string target, string? name)
    {
        lock (gate) return entries.Any(entry => entry.Matches(kind, target, name));
    }

    /// <summary>Records a change once per target; a second application of the same change keeps the original snapshot.</summary>
    public void Record(JournalEntry entry)
    {
        lock (gate)
        {
            entry.Session ??= ActiveSession;
            if (entries.Any(existing => existing.Matches(entry.Kind, entry.Target, entry.Name))) return;
            entries.Add(entry);
            Save();
        }
    }

    public void Complete(JournalEntry entry)
    {
        lock (gate)
        {
            entries.Remove(entry);
            Save();
        }
    }

    /// <summary>Undoes the given kinds only, leaving everything else alone.</summary>
    public int Restore(params ChangeKind[] kinds) => RestoreMatching(entry => kinds.Contains(entry.Kind));

    /// <summary>Undoes everything recorded, in the restore order.</summary>
    public int RestoreAll() => RestoreMatching(_ => true);

    /// <summary>
    /// Undoes everything except the given kinds. A boot entry is the one thing that must survive a
    /// restart: deleting it at startup would silently undo a processor limit he set on purpose.
    /// </summary>
    public int RestoreAllExcept(params ChangeKind[] kinds) => RestoreMatching(entry => !kinds.Contains(entry.Kind));

    /// <summary>Undoes only the entries one session created, and leaves his own changes alone.</summary>
    public int RestoreSession(string session) => RestoreMatching(entry => string.Equals(entry.Session, session, StringComparison.Ordinal));

    /// <summary>
    /// Restores the matching entries in the order that matters and returns how many could not be
    /// put back. A failed entry stays in the journal and is retried, so the caller must report it.
    /// </summary>
    private int RestoreMatching(Func<JournalEntry, bool> matches)
    {
        var failed = 0;
        foreach (var kind in RestoreOrder)
        {
            foreach (var entry in Snapshot(kind).Where(matches))
            {
                // Exactly one restorer may claim a kind. Two claiming it would mean one of them
                // silently did nothing while the entry was deleted as if it had been restored.
                var claimants = Restorers().Where(candidate => candidate.Handles(kind)).ToArray();
                if (claimants.Length != 1)
                {
                    Core.AppLog.Current.Error($"restore: {claimants.Length} restorers claim {kind}, so {entry.Target} was left in the journal");
                    failed++;
                    continue;
                }
                try
                {
                    claimants[0].Restore(entry);
                    Complete(entry);
                }
                catch
                {
                    // Keep the entry: a later launch retries it, exactly as 1.9.1 did.
                    failed++;
                }
            }
        }
        return failed;
    }

    private IReadOnlyList<JournalEntry> Snapshot(ChangeKind kind)
    {
        lock (gate) return entries.Where(entry => entry.Kind == kind).ToArray();
    }

    private IReadOnlyList<IChangeRestorer> Restorers()
    {
        lock (gate) return restorers.ToArray();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(path)) return;
            var document = JsonSerializer.Deserialize<JournalDocument>(File.ReadAllText(path), JsonOptions);
            if (document is null) return;
            entries.Clear();
            entries.AddRange(document.Entries);
        }
        catch
        {
            // An unreadable journal must not stop the app from starting.
        }
    }

    private void Save()
    {
        try
        {
            AppPaths.EnsureLocalFolder();
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new JournalDocument { Entries = entries }, JsonOptions));
            File.Move(temp, path, true);
        }
        catch
        {
            // Nothing to do here: the in-memory journal still restores this session.
        }
    }

    /// <summary>
    /// Imports the two snapshot files 1.9.1 wrote, so a session left open across the upgrade
    /// is still undone. Runs once; the legacy files are removed afterwards.
    /// </summary>
    public void ImportLegacySnapshots()
    {
        ImportLegacyPerformance(AppPaths.LegacyPerformanceSnapshot);
        ImportLegacyNetwork(AppPaths.LegacyNetworkSnapshot);
    }

    private void ImportLegacyPerformance(string file)
    {
        if (!File.Exists(file)) return;
        try
        {
            var legacy = JsonSerializer.Deserialize<LegacyPerformanceSnapshot>(File.ReadAllText(file), JsonOptions);
            if (legacy is not null)
            {
                lock (gate)
                {
                    if (!string.IsNullOrWhiteSpace(legacy.PowerScheme))
                        AddImported(new JournalEntry { Kind = ChangeKind.PowerPlan, Target = "active-scheme", PreviousValue = legacy.PowerScheme });

                    if (legacy.Processes is not null)
                        foreach (var item in legacy.Processes)
                            AddImported(new JournalEntry
                            {
                                Kind = ChangeKind.ProcessPriority,
                                Target = item.Key + ":" + item.Value.StartedUtcTicks,
                                PreviousValue = item.Value.Priority.ToString(),
                                Existed = true
                            });

                    if (legacy.Gpu is not null)
                        foreach (var item in legacy.Gpu)
                            AddImported(new JournalEntry
                            {
                                Kind = ChangeKind.GpuPreference,
                                Target = item.Key,
                                Existed = item.Value.HadValue,
                                PreviousValue = item.Value.Value,
                                ValueKind = JournalValueKind.String
                            });

                    if (legacy.CoreLimitCaptured)
                        AddImported(new JournalEntry
                        {
                            Kind = ChangeKind.BootEntry,
                            Target = "current",
                            Name = "numproc",
                            Existed = !string.IsNullOrWhiteSpace(legacy.CoreLimitValue),
                            PreviousValue = legacy.CoreLimitValue
                        });

                    if (legacy.CpuTuningCaptured)
                    {
                        AddImported(new JournalEntry { Kind = ChangeKind.ProcessorSetting, Target = "SCHEME_CURRENT", Name = "CPMINCORES", Existed = !string.IsNullOrWhiteSpace(legacy.CoreParkingValue), PreviousValue = legacy.CoreParkingValue });
                        AddImported(new JournalEntry { Kind = ChangeKind.ProcessorSetting, Target = "SCHEME_CURRENT", Name = "PERFBOOSTMODE", Existed = !string.IsNullOrWhiteSpace(legacy.BoostModeValue), PreviousValue = legacy.BoostModeValue });
                    }

                    Save();
                }
            }
            File.Delete(file);
        }
        catch
        {
            // Leave the legacy file in place; nothing is lost by trying again next launch.
        }
    }

    private void ImportLegacyNetwork(string file)
    {
        if (!File.Exists(file)) return;
        try
        {
            var legacy = JsonSerializer.Deserialize<LegacyNetworkSnapshot>(File.ReadAllText(file), JsonOptions);
            if (legacy is not null)
            {
                lock (gate)
                {
                    foreach (var service in legacy.Services ?? new List<LegacyService>())
                        AddImported(new JournalEntry { Kind = ChangeKind.ServiceState, Target = service.Name, Existed = true, PreviousValue = service.WasRunning ? "running" : "stopped" });

                    foreach (var value in legacy.Registry ?? new List<LegacyRegistryValue>())
                        AddImported(new JournalEntry
                        {
                            Kind = ChangeKind.RegistryValue,
                            Target = value.Path,
                            Name = value.Name,
                            Existed = value.Existed,
                            PreviousValue = value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            ValueKind = JournalValueKind.DWord
                        });

                    if (legacy.NicPowerChanged)
                        AddImported(new JournalEntry { Kind = ChangeKind.AdapterPower, Target = "physical-adapters", Existed = true });

                    if (!string.IsNullOrWhiteSpace(legacy.QosName))
                        AddImported(new JournalEntry { Kind = ChangeKind.QosPolicy, Target = legacy.QosName!, Existed = true });

                    Save();
                }
            }
            File.Delete(file);
        }
        catch
        {
            // Same as above: keep the file and retry next launch.
        }
    }

    private void AddImported(JournalEntry entry)
    {
        if (entries.Any(existing => existing.Matches(entry.Kind, entry.Target, entry.Name))) return;
        entries.Add(entry);
    }

    private sealed class JournalDocument
    {
        public int Version { get; set; } = 1;
        public List<JournalEntry> Entries { get; set; } = new();
    }

    private sealed class LegacyPerformanceSnapshot
    {
        public string? PowerScheme { get; set; }
        public int? TargetProcessId { get; set; }
        public long? TargetStartedUtcTicks { get; set; }
        public Dictionary<int, LegacyProcess>? Processes { get; set; }
        public Dictionary<string, LegacyRegistrySnapshot>? Gpu { get; set; }
        public bool CoreLimitCaptured { get; set; }
        public string? CoreLimitValue { get; set; }
        public bool CpuTuningCaptured { get; set; }
        public string? CoreParkingValue { get; set; }
        public string? BoostModeValue { get; set; }
    }

    private sealed class LegacyProcess
    {
        public long StartedUtcTicks { get; set; }
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public System.Diagnostics.ProcessPriorityClass Priority { get; set; }
    }

    private sealed class LegacyRegistrySnapshot
    {
        public bool HadValue { get; set; }
        public string? Value { get; set; }
    }

    private sealed class LegacyNetworkSnapshot
    {
        public List<LegacyService>? Services { get; set; }
        public List<LegacyRegistryValue>? Registry { get; set; }
        public bool NicPowerChanged { get; set; }
        public string? QosName { get; set; }
        public bool Applied { get; set; }
    }

    private sealed class LegacyService
    {
        public string Name { get; set; } = "";
        public bool WasRunning { get; set; }
    }

    private sealed class LegacyRegistryValue
    {
        public string Path { get; set; } = "";
        public string Name { get; set; } = "";
        public bool Existed { get; set; }
        public int Value { get; set; }
    }
}
