using System.Globalization;
using Microsoft.Win32;
using GameLagDoctor.Core.Journal;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// The "unlock the machine" set applied when a performance session starts: the power settings
/// Windows exposes through powercfg, and the few registry switches Microsoft documents for
/// power throttling, the game recorder and foreground scheduling.
///
/// Everything here is journalled before it is written, so stopping the session puts it back, and
/// every item is read back after it is applied so the app reports what actually took effect on
/// this machine instead of claiming all of it did.
///
/// What is deliberately NOT here: CPU or GPU power limits, memory timings, fan curves - anything
/// that writes to hardware registers. That needs a kernel driver, it is what overheats machines,
/// and anti-cheat blocks it.
/// </summary>
public sealed class MaximumPerformanceService : IChangeRestorer
{
    private const string PriorityControl = @"SYSTEM\CurrentControlSet\Control\PriorityControl";
    private const string PowerThrottling = @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling";
    private const string GameConfigStore = @"System\GameConfigStore";
    private const string GameDvr = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";

    /// <summary>
    /// Windows' own power settings: processor floor and ceiling, core parking, PCIe link power, USB
    /// suspend. They are addressed by GUID because Windows translates the friendly names, and a
    /// value that cannot be read is never written: an unreadable previous value means the change
    /// could not be put back, so it is reported as skipped instead.
    /// </summary>
    public static readonly (string Subgroup, string Setting, string Key, int Value)[] PowerSettings =
    {
        (PowerScheme.ProcessorSubgroup, PowerScheme.ThrottleMin, nameof(Core.S.MaxPerfPROCTHROTTLEMIN), 100),
        (PowerScheme.ProcessorSubgroup, PowerScheme.ThrottleMax, nameof(Core.S.MaxPerfPROCTHROTTLEMAX), 100),
        (PowerScheme.ProcessorSubgroup, PowerScheme.MinCores, nameof(Core.S.MaxPerfCPMINCORES), 100),
        (PowerScheme.PcieSubgroup, PowerScheme.Aspm, nameof(Core.S.MaxPerfASPM), 0),
        (PowerScheme.UsbSubgroup, PowerScheme.UsbSelectiveSuspend, nameof(Core.S.MaxPerfUSBSELECTIVESUSPEND), 0)
    };

    /// <summary>
    /// The registry switches this class turns off or on, in one table. Public so the self-test reads
    /// exactly the values that are written instead of keeping a second copy of the paths.
    /// </summary>
    public static readonly (string Key, RegistryHive Hive, string Path, string Name, int Value)[] MachineSwitches =
    {
        (nameof(Core.S.MaxPerfPowerThrottling), RegistryHive.LocalMachine, PowerThrottling, "PowerThrottlingOff", 1),
        (nameof(Core.S.MaxPerfGameDvr), RegistryHive.CurrentUser, GameConfigStore, "GameDVR_Enabled", 0),
        (nameof(Core.S.MaxPerfGameBarCapture), RegistryHive.CurrentUser, GameDvr, "AppCaptureEnabled", 0),
        (nameof(Core.S.MaxPerfPrioritySeparation), RegistryHive.LocalMachine, PriorityControl, "Win32PrioritySeparation", 0x26)
    };

    private readonly IProcessRunner runner;
    private readonly IRegistryStore registry;
    private readonly ChangeJournalService journal;
    private readonly PowerPlanService powerPlan;

    /// <summary>The AC value each power setting had before the session touched it, read before the plan switch.</summary>
    private readonly Dictionary<string, int?> previousPowerValues = new(StringComparer.OrdinalIgnoreCase);

    public MaximumPerformanceService(IProcessRunner runner, IRegistryStore registry, ChangeJournalService journal, PowerPlanService powerPlan)
    {
        this.runner = runner;
        this.registry = registry;
        this.journal = journal;
        this.powerPlan = powerPlan;
        journal.Register(this);
    }

    public bool Handles(ChangeKind kind) => kind is ChangeKind.PowerSetting or ChangeKind.AppRegistry;

    public void Restore(JournalEntry entry)
    {
        switch (entry.Kind)
        {
            case ChangeKind.PowerSetting:
            {
                var parts = entry.Target.Split('/');
                if (parts.Length != 2) throw new InvalidOperationException("the power setting in the journal has no subgroup and setting");
                if (string.IsNullOrWhiteSpace(entry.PreviousValue))
                {
                    // Written by an older build that could not read the value first. There is
                    // nothing to put back, so it is reported and cleared instead of failing on every
                    // launch and making every --restore-all exit non-zero.
                    Core.AppLog.Current.Warn("power setting " + entry.Target + " has no previous value in the journal and was left as it is");
                    return;
                }
                if (!int.TryParse(entry.PreviousValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var previous))
                    throw new InvalidOperationException("the previous value of " + entry.Target + " is not a number");
                PowerScheme.WriteAcValue(runner, parts[0], parts[1], previous);
                PowerScheme.ActivateCurrent(runner);
                break;
            }
            case ChangeKind.AppRegistry:
            {
                var (hive, path) = SplitRegistryTarget(entry.Target);
                if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("the registry path in the journal is empty");
                if (entry.Existed)
                {
                    if (!registry.Write(hive, path, entry.Name ?? string.Empty, entry.ValueKind, entry.PreviousValue))
                        throw new InvalidOperationException("the previous value of " + entry.Name + " could not be written back");
                }
                else if (!registry.DeleteValue(hive, path, entry.Name ?? string.Empty))
                {
                    throw new InvalidOperationException("the value " + entry.Name + " could not be removed");
                }
                break;
            }
        }
    }

    /// <summary>The journal stores the hive with the path, so the restorer knows where to write.</summary>
    private static (RegistryHive Hive, string Path) SplitRegistryTarget(string target)
    {
        var separator = target.IndexOf('\\');
        if (separator <= 0) return (RegistryHive.LocalMachine, target);
        var hive = target[..separator];
        var path = target[(separator + 1)..];
        return hive.ToLowerInvariant() switch
        {
            "currentuser" or "hkcu" => (RegistryHive.CurrentUser, path),
            "localmachine" or "hklm" => (RegistryHive.LocalMachine, path),
            "classesroot" or "hkcr" => (RegistryHive.ClassesRoot, path),
            "users" or "hku" => (RegistryHive.Users, path),
            "currentconfig" or "hkcc" => (RegistryHive.CurrentConfig, path),
            _ => (RegistryHive.LocalMachine, target)
        };
    }

    /// <summary>
    /// Reads the previous AC value of every power setting this apply will touch. The session calls
    /// this before it switches the plan: the plan it switches to has no per-plan values of its own,
    /// so reading after the switch found nothing to put back and skipped every setting.
    /// </summary>
    public void SnapshotPowerSettings()
    {
        lock (previousPowerValues)
        {
            foreach (var (subgroup, setting, _, _) in PowerSettings)
                previousPowerValues[subgroup + "/" + setting] = PowerScheme.ReadAcValue(registry, subgroup, setting);
        }
    }

    /// <summary>
    /// Applies the set and reports, item by item, what took effect. Nothing is claimed that was
    /// not read back afterwards.
    /// </summary>
    public MaximumPerformanceReport Apply(bool powerPlanApplied)
    {
        var applied = new List<string>();
        var skipped = new List<string>();

        // The plan is switched once, by the session that starts it; re-running it here would write
        // the same value twice and report a change that did not happen.
        if (powerPlanApplied) applied.Add(nameof(Core.S.MaxPerfPowerPlan));
        else skipped.Add(nameof(Core.S.MaxPerfPowerPlan));

        foreach (var (subgroup, setting, key, value) in PowerSettings)
        {
            try
            {
                // Never write a value that could not be read first: without the previous value the
                // change could not be put back, so it is not made at all. The read is the one taken
                // before the plan switch when there is one.
                var id = subgroup + "/" + setting;
                int? previous;
                lock (previousPowerValues)
                {
                    if (!previousPowerValues.TryGetValue(id, out previous))
                        previous = PowerScheme.ReadAcValue(registry, subgroup, setting);
                }
                if (previous is null) { skipped.Add(key); continue; }
                journal.Record(new JournalEntry
                {
                    Kind = ChangeKind.PowerSetting,
                    Target = subgroup + "/" + setting,
                    Existed = true,
                    PreviousValue = previous.Value.ToString(CultureInfo.InvariantCulture),
                    AppliedValue = value.ToString(CultureInfo.InvariantCulture)
                });
                PowerScheme.WriteAcValue(runner, subgroup, setting, value);
                if (PowerScheme.ReadAcValue(registry, subgroup, setting) == value) applied.Add(key);
                else skipped.Add(key);
            }
            catch
            {
                skipped.Add(key);
            }
        }
        try { PowerScheme.ActivateCurrent(runner); } catch { }

        foreach (var (key, hive, path, name, value) in MachineSwitches)
            ApplyRegistry(key, hive, path, name, value, applied, skipped);

        // The snapshot belongs to this apply. Left in place, a later apply that was not preceded by
        // one would journal the values from the previous session as "previous".
        lock (previousPowerValues) previousPowerValues.Clear();

        return new MaximumPerformanceReport(applied, skipped);
    }

    private void ApplyRegistry(string key, RegistryHive hive, string path, string name, int value, List<string> applied, List<string> skipped)
    {
        try
        {
            var previous = registry.Read(hive, path, name);
            journal.Record(new JournalEntry
            {
                Kind = ChangeKind.AppRegistry,
                Target = hive + @"\" + path,
                Name = name,
                Existed = previous.Existed,
                PreviousValue = previous.Value,
                AppliedValue = value.ToString(CultureInfo.InvariantCulture),
                ValueKind = JournalValueKind.DWord
            });
            if (!registry.WriteDword(hive, path, name, value)) { skipped.Add(key); return; }
            if (registry.ReadDword(hive, path, name) == value) applied.Add(key);
            else skipped.Add(key);
        }
        catch
        {
            skipped.Add(key);
        }
    }

}

/// <summary>Which of the maximum-performance items took effect, by string key so it follows the UI language.</summary>
public sealed record MaximumPerformanceReport(IReadOnlyList<string> Applied, IReadOnlyList<string> Skipped)
{
    public int Total => Applied.Count + Skipped.Count;
}
