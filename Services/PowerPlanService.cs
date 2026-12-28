using System.Text.RegularExpressions;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Journal;
using GameLagDoctor.Infrastructure;

namespace GameLagDoctor.Services;

/// <summary>
/// Windows power plans, the per-plan processor values and the boot processor count.
/// Every change is recorded in the journal before it is made, so it can be put back.
/// </summary>
public sealed class PowerPlanService : IChangeRestorer
{
    private const string ActiveSchemeTarget = "active-scheme";
    private const string ProcessorTarget = "SCHEME_CURRENT";
    private const string BootTarget = "current";

    /// <summary>The processor settings this app touches, by GUID, so no localised name is involved.</summary>
    private static readonly string[] ProcessorSettings = { PowerScheme.MinCores, PowerScheme.PerfBoostMode };

    private readonly IProcessRunner runner;
    private readonly IRegistryStore registry;
    private readonly ChangeJournalService journal;

    public PowerPlanService(IProcessRunner runner, IRegistryStore registry, ChangeJournalService journal)
    {
        this.runner = runner;
        this.registry = registry;
        this.journal = journal;
        journal.Register(this);
    }

    public bool Handles(ChangeKind kind) =>
        kind is ChangeKind.PowerPlan or ChangeKind.ProcessorSetting or ChangeKind.BootEntry;

    public void Restore(JournalEntry entry)
    {
        switch (entry.Kind)
        {
            case ChangeKind.PowerPlan:
                Activate(entry.PreviousValue ?? CurrentScheme());
                break;
            case ChangeKind.ProcessorSetting:
                RestoreProcessorSettings(entry.PreviousValue);
                break;
            case ChangeKind.BootEntry:
                var arguments = string.IsNullOrWhiteSpace(entry.PreviousValue)
                    ? "/deletevalue {current} numproc"
                    : $"/set {{current}} numproc {entry.PreviousValue}";
                var result = runner.Capture("bcdedit.exe", arguments, 15000);
                if (result.ExitCode != 0 && !(string.IsNullOrWhiteSpace(entry.PreviousValue) && IsMissingEntry(result.Output)))
                    throw new InvalidOperationException(result.Output.Trim());
                break;
        }
    }

    /// <summary>
    /// Switches to a high-performance plan and returns false when this machine has none. Windows 11
    /// hides the high-performance plan on most machines, and reporting the current plan as applied
    /// was a claim the app had not earned.
    /// </summary>
    public bool EnableBestPerformance()
    {
        var scheme = BestPerformanceScheme();
        if (scheme is null) return false;
        if (!journal.Contains(ChangeKind.PowerPlan, ActiveSchemeTarget, null))
            journal.Record(new JournalEntry { Kind = ChangeKind.PowerPlan, Target = ActiveSchemeTarget, PreviousValue = CurrentScheme(), Existed = true });
        Activate(scheme);
        return true;
    }

    /// <summary>Creates and switches to a high-performance plan when Windows does not offer one.</summary>
    public bool CreateHighPerformancePlan()
    {
        try
        {
            var previous = CurrentScheme();
            if (!journal.Contains(ChangeKind.PowerPlan, ActiveSchemeTarget, null))
                journal.Record(new JournalEntry { Kind = ChangeKind.PowerPlan, Target = ActiveSchemeTarget, PreviousValue = previous, Existed = true });
            // Windows' own high-performance template.
            var result = runner.Capture("powercfg.exe", "/DUPLICATESCHEME 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", 8000);
            if (result.ExitCode != 0) return false;
            var match = Regex.Match(result.Output, @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
            if (!match.Success) return false;
            Activate(match.Value);
            return true;
        }
        catch { return false; }
    }

    public void RestorePowerPlan() => journal.Restore(ChangeKind.PowerPlan);

    /// <summary>Keeps every core unparked and asks for the highest boost state; the previous values are journalled first.</summary>
    public void ApplyCpuScheduling()
    {
        if (!journal.HasAny(ChangeKind.ProcessorSetting))
            journal.Record(new JournalEntry
            {
                Kind = ChangeKind.ProcessorSetting,
                Target = ProcessorTarget,
                Name = "SUB_PROCESSOR",
                Existed = true,
                PreviousValue = string.Join(";", ProcessorSettings.Select(setting => setting + "=" + (ReadPowerValue(setting) ?? string.Empty)))
            });

        // Only the settings whose previous value could be read are touched: a value that cannot be
        // put back must not be changed in the first place.
        if (ReadPowerValue(PowerScheme.MinCores) is not null)
            PowerScheme.WriteAcValue(runner, PowerScheme.ProcessorSubgroup, PowerScheme.MinCores, 100);
        if (ReadPowerValue(PowerScheme.PerfBoostMode) is not null)
            PowerScheme.WriteAcValue(runner, PowerScheme.ProcessorSubgroup, PowerScheme.PerfBoostMode, 2);
        PowerScheme.ActivateCurrent(runner);
    }

    public void RestoreCpuSchedulingNow() => journal.Restore(ChangeKind.ProcessorSetting);

    private void RestoreProcessorSettings(string? previousValue)
    {
        foreach (var pair in (previousValue ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[1])) continue;
            if (int.TryParse(parts[1], out var value))
                PowerScheme.WriteAcValue(runner, PowerScheme.ProcessorSubgroup, parts[0], value);
        }
        PowerScheme.ActivateCurrent(runner);
    }

    /// <summary>The number of processors Windows is allowed to start, as set in the boot entry.</summary>
    public int? CurrentCoreLimit() => int.TryParse(ReadBootValue("numproc"), out var cores) && cores > 0 ? cores : null;

    public bool CoreLimitExists() => !string.IsNullOrWhiteSpace(ReadBootValue("numproc"));

    public void SetCoreLimit(int? cores)
    {
        if (!journal.Contains(ChangeKind.BootEntry, BootTarget, "numproc"))
        {
            var current = ReadBootValue("numproc");
            journal.Record(new JournalEntry
            {
                Kind = ChangeKind.BootEntry,
                Target = BootTarget,
                Name = "numproc",
                Existed = !string.IsNullOrWhiteSpace(current),
                PreviousValue = current
            });
        }

        var arguments = cores is int wanted ? $"/set {{current}} numproc {wanted}" : "/deletevalue {current} numproc";
        var result = runner.Capture("bcdedit.exe", arguments, 15000);
        if (result.ExitCode == 0) return;
        if (cores is null && IsMissingEntry(result.Output)) return;
        throw new InvalidOperationException(result.Output.Trim());
    }

    public string? ReadBootValue(string name)
    {
        try
        {
            var result = runner.Capture("bcdedit.exe", "/enum {current}", 15000);
            foreach (var line in result.Output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
                var rest = trimmed[name.Length..].Trim();
                return rest.Length == 0 ? null : rest;
            }
        }
        catch { }
        return null;
    }

    private string CurrentScheme()
    {
        var result = runner.Capture("powercfg.exe", "/GETACTIVESCHEME", 5000);
        var match = Regex.Match(result.Output, @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
        if (result.ExitCode != 0 || !match.Success) throw new InvalidOperationException(S.ErrorReadPowerPlan);
        return match.Value;
    }

    /// <summary>The high-performance plan's GUID, or null when this machine has neither one.</summary>
    private string? BestPerformanceScheme()
    {
        // The two plans Windows ships are fixed GUIDs, so they are found by id, not by their
        // translated names: High performance, then Ultimate Performance.
        foreach (var known in new[] { "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", "e9a42b02-d5df-448d-aa00-03f14749eb61" })
        {
            var result = runner.Capture("powercfg.exe", "/LIST", 5000);
            if (result.ExitCode != 0) throw new InvalidOperationException(S.ErrorListPowerPlans);
            var present = result.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Any(line => line.Contains(known, StringComparison.OrdinalIgnoreCase));
            if (present) return known;
        }
        return null;
    }

    private void Activate(string scheme)
    {
        var result = runner.Capture("powercfg.exe", "/SETACTIVE " + scheme, 8000);
        if (result.ExitCode != 0) throw new InvalidOperationException(result.Output.Trim());
    }

    private void RunPower(string arguments)
    {
        var result = runner.Capture("powercfg.exe", arguments, 8000);
        if (result.ExitCode != 0) throw new InvalidOperationException(result.Output.Trim());
    }

    /// <summary>
    /// The current AC value of one processor setting, read from the active plan's registry values.
    /// powercfg prints its labels in the system language, so parsing that text returned null on a
    /// non-English Windows and the change was applied without a value to put back.
    /// </summary>
    private string? ReadPowerValue(string settingGuid)
    {
        try
        {
            var value = PowerScheme.ReadAcValue(registry, PowerScheme.ProcessorSubgroup, settingGuid);
            return value?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch { return null; }
    }

    private static bool IsMissingEntry(string output) =>
        output.Contains("not found", StringComparison.OrdinalIgnoreCase)
        || output.Contains("Element not found", StringComparison.OrdinalIgnoreCase)
        || output.Contains("لم يتم العثور", StringComparison.Ordinal)
        || output.Contains("العثور", StringComparison.Ordinal);
}
