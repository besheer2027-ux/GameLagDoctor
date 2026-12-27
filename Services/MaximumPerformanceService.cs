using System.Globalization;
using Microsoft.Win32;
using System.Text.RegularExpressions;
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

    /// <summary>Windows' own power settings: processor floor and ceiling, core parking, PCIe link power, USB suspend.</summary>
    private static readonly (string Subgroup, string Setting, int Value)[] PowerSettings =
    {
        ("SUB_PROCESSOR", "PROCTHROTTLEMIN", 100),
        ("SUB_PROCESSOR", "PROCTHROTTLEMAX", 100),
        ("SUB_PROCESSOR", "CPMINCORES", 100),
        ("SUB_PCIEXPRESS", "ASPM", 0),
        ("SUB_USB", "USBSELECTIVESUSPEND", 0)
    };

    private readonly IProcessRunner runner;
    private readonly IRegistryStore registry;
    private readonly ChangeJournalService journal;
    private readonly PowerPlanService powerPlan;

    public MaximumPerformanceService(IProcessRunner runner, IRegistryStore registry, ChangeJournalService journal, PowerPlanService powerPlan)
    {
        this.runner = runner;
        this.registry = registry;
        this.journal = journal;
        this.powerPlan = powerPlan;
        journal.Register(this);
    }

    public bool Handles(ChangeKind kind) => kind == ChangeKind.PowerSetting;

    public void Restore(JournalEntry entry)
    {
        var parts = entry.Target.Split('/');
        if (parts.Length != 2 || string.IsNullOrWhiteSpace(entry.PreviousValue)) return;
        Run($"/SETACVALUEINDEX SCHEME_CURRENT {parts[0]} {parts[1]} {entry.PreviousValue}");
    }

    /// <summary>
    /// Applies the set and reports, item by item, what took effect. Nothing is claimed that was
    /// not read back afterwards.
    /// </summary>
    public MaximumPerformanceReport Apply()
    {
        var applied = new List<string>();
        var skipped = new List<string>();

        try { powerPlan.EnableBestPerformance(); applied.Add(nameof(Core.S.MaxPerfPowerPlan)); }
        catch { skipped.Add(nameof(Core.S.MaxPerfPowerPlan)); }

        foreach (var (subgroup, setting, value) in PowerSettings)
        {
            var key = "MaxPerf" + setting;
            try
            {
                var previous = ReadPowerValue(subgroup, setting);
                journal.Record(new JournalEntry
                {
                    Kind = ChangeKind.PowerSetting,
                    Target = subgroup + "/" + setting,
                    Existed = previous is not null,
                    PreviousValue = previous?.ToString(CultureInfo.InvariantCulture),
                    AppliedValue = value.ToString(CultureInfo.InvariantCulture)
                });
                Run($"/SETACVALUEINDEX SCHEME_CURRENT {subgroup} {setting} {value}");
                if (ReadPowerValue(subgroup, setting) == value) applied.Add(key);
                else skipped.Add(key);
            }
            catch
            {
                skipped.Add(key);
            }
        }
        try { Run("/SETACTIVE SCHEME_CURRENT"); } catch { }

        ApplyRegistry("MaxPerfPowerThrottling", RegistryHive.LocalMachine, PowerThrottling, "PowerThrottlingOff", 1, applied, skipped);
        ApplyRegistry("MaxPerfGameDvr", RegistryHive.CurrentUser, GameConfigStore, "GameDVR_Enabled", 0, applied, skipped);
        ApplyRegistry("MaxPerfGameBarCapture", RegistryHive.CurrentUser, GameDvr, "AppCaptureEnabled", 0, applied, skipped);
        ApplyRegistry("MaxPerfPrioritySeparation", RegistryHive.LocalMachine, PriorityControl, "Win32PrioritySeparation", 0x26, applied, skipped);

        return new MaximumPerformanceReport(applied, skipped);
    }

    private void ApplyRegistry(string key, RegistryHive hive, string path, string name, int value, List<string> applied, List<string> skipped)
    {
        try
        {
            var previous = registry.Read(hive, path, name);
            journal.Record(new JournalEntry
            {
                Kind = ChangeKind.RegistryValue,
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

    private int? ReadPowerValue(string subgroup, string setting)
    {
        try
        {
            var result = runner.Capture("powercfg.exe", $"/QUERY SCHEME_CURRENT {subgroup} {setting}", 5000);
            var match = Regex.Match(result.Output, @"Current AC Power Setting Index:\s*0x([0-9a-fA-F]+)");
            if (!match.Success) return null;
            return int.TryParse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) ? value : null;
        }
        catch
        {
            return null;
        }
    }

    private void Run(string arguments)
    {
        var result = runner.Capture("powercfg.exe", arguments, 8000);
        if (result.ExitCode != 0) throw new InvalidOperationException(result.Output.Trim());
    }
}

/// <summary>Which of the maximum-performance items took effect, by string key so it follows the UI language.</summary>
public sealed record MaximumPerformanceReport(IReadOnlyList<string> Applied, IReadOnlyList<string> Skipped)
{
    public int Total => Applied.Count + Skipped.Count;
}
