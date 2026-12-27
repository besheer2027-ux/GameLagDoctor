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

    private static readonly string[] ProcessorSettings = { "CPMINCORES", "PERFBOOSTMODE" };

    private readonly IProcessRunner runner;
    private readonly ChangeJournalService journal;

    public PowerPlanService(IProcessRunner runner, ChangeJournalService journal)
    {
        this.runner = runner;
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

    public void EnableBestPerformance()
    {
        if (!journal.Contains(ChangeKind.PowerPlan, ActiveSchemeTarget, null))
            journal.Record(new JournalEntry { Kind = ChangeKind.PowerPlan, Target = ActiveSchemeTarget, PreviousValue = CurrentScheme(), Existed = true });
        Activate(BestPerformanceScheme());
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

        RunPower("/SETACVALUEINDEX SCHEME_CURRENT SUB_PROCESSOR CPMINCORES 100");
        RunPower("/SETACVALUEINDEX SCHEME_CURRENT SUB_PROCESSOR PERFBOOSTMODE 2");
        RunPower("/SETACTIVE SCHEME_CURRENT");
    }

    public void RestoreCpuSchedulingNow() => journal.Restore(ChangeKind.ProcessorSetting);

    private void RestoreProcessorSettings(string? previousValue)
    {
        foreach (var pair in (previousValue ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[1])) continue;
            RunPower($"/SETACVALUEINDEX SCHEME_CURRENT SUB_PROCESSOR {parts[0]} {ToIndex(parts[1])}");
        }
        RunPower("/SETACTIVE SCHEME_CURRENT");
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

    private string BestPerformanceScheme()
    {
        var result = runner.Capture("powercfg.exe", "/LIST", 5000);
        if (result.ExitCode != 0) throw new InvalidOperationException(S.ErrorListPowerPlans);
        var preferred = result.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.Contains("Ultimate Performance", StringComparison.OrdinalIgnoreCase)
                || line.Contains("High performance", StringComparison.OrdinalIgnoreCase)
                || line.Contains("أداء فائق", StringComparison.OrdinalIgnoreCase)
                || line.Contains("أداء عالي", StringComparison.OrdinalIgnoreCase))
            .Select(line => Regex.Match(line, @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}").Value)
            .FirstOrDefault(guid => !string.IsNullOrWhiteSpace(guid));
        return string.IsNullOrWhiteSpace(preferred) ? CurrentScheme() : preferred;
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

    private string? ReadPowerValue(string setting)
    {
        try
        {
            var result = runner.Capture("powercfg.exe", $"/query SCHEME_CURRENT SUB_PROCESSOR {setting}", 8000);
            foreach (var line in result.Output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("Current AC Power Setting Index", StringComparison.OrdinalIgnoreCase)) continue;
                var colon = trimmed.IndexOf(':');
                return colon >= 0 ? trimmed[(colon + 1)..].Trim() : null;
            }
        }
        catch { }
        return null;
    }

    private static string ToIndex(string raw)
    {
        var value = raw.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && int.TryParse(value[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hex))
            return hex.ToString();
        return int.TryParse(value, out var plain) ? plain.ToString() : "0";
    }

    private static bool IsMissingEntry(string output) =>
        output.Contains("not found", StringComparison.OrdinalIgnoreCase)
        || output.Contains("Element not found", StringComparison.OrdinalIgnoreCase)
        || output.Contains("لم يتم العثور", StringComparison.Ordinal)
        || output.Contains("العثور", StringComparison.Ordinal);
}
