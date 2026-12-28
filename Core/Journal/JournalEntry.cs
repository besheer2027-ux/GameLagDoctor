namespace GameLagDoctor.Core.Journal;

/// <summary>Every kind of change the app is allowed to make, and therefore to undo.</summary>
public enum ChangeKind
{
    ProcessPriority,
    GpuPreference,
    PowerPlan,
    ProcessorSetting,
    PowerSetting,
    BootEntry,
    RegistryValue,

    /// <summary>The app's own documented switches (GameDVR, power throttling, priority separation).
    /// A separate kind, so the network restorer cannot claim them.</summary>
    AppRegistry,
    ServiceState,
    AdapterPower,
    QosPolicy
}

public enum JournalValueKind { DWord, String, ExpandString, QWord, Other }

/// <summary>
/// One recorded change: what it touched, what was there before, and what was written.
/// Undoing an entry means putting <see cref="PreviousValue"/> back, or removing the value
/// when <see cref="Existed"/> is false.
/// </summary>
public sealed class JournalEntry
{
    public ChangeKind Kind { get; set; }
    public string Target { get; set; } = "";
    public string? Name { get; set; }
    public bool Existed { get; set; }
    public string? PreviousValue { get; set; }
    public string? AppliedValue { get; set; }
    public JournalValueKind ValueKind { get; set; } = JournalValueKind.DWord;

    /// <summary>
    /// The session that created this entry. A game session restores only its own entries, so
    /// closing a game never undoes a setting he changed by hand.
    /// </summary>
    public string? Session { get; set; }
    public DateTimeOffset RecordedAt { get; set; } = DateTimeOffset.UtcNow;

    public bool Matches(ChangeKind kind, string target, string? name) =>
        Kind == kind &&
        string.Equals(Target, target, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Name, name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A service that knows how to put one kind of change back.</summary>
public interface IChangeRestorer
{
    bool Handles(ChangeKind kind);

    /// <summary>Throws when the change could not be undone; the entry then stays in the journal for a later retry.</summary>
    void Restore(JournalEntry entry);
}
