using Microsoft.Win32;

namespace GameLagDoctor.Infrastructure;

/// <summary>
/// The active power plan's AC values, read and written by GUID. Windows translates the setting
/// names into the user's own language, so a value read by parsing powercfg's text is null on a
/// non-English Windows; the GUIDs and the registry values are the same in every language.
/// </summary>
public static class PowerScheme
{
    public const string ProcessorSubgroup = "54533251-82be-4824-96c1-47b60b740d00";
    public const string ThrottleMin = "893dee8e-2bef-41e0-89c6-b55d0929964c";
    public const string ThrottleMax = "bc5038f7-23e0-4960-96da-33abaf5935ec";
    public const string MinCores = "0cc5b647-c1df-4637-891a-dec35c318583";
    public const string PerfBoostMode = "be337238-0d82-4146-a960-4f3749d470c7";
    public const string PcieSubgroup = "501a4d13-42af-4429-9fd1-a8218c268e20";
    public const string Aspm = "ee12f906-d277-404b-b6da-e5fa1a576df5";
    public const string UsbSubgroup = "2a737441-1930-4402-8d77-b2bebba308a3";
    public const string UsbSelectiveSuspend = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";

    private const string Root = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
    private const string DefaultsRoot = @"SYSTEM\CurrentControlSet\Control\Power\PowerSettings";
    private const string ActiveValue = "ActivePowerScheme";

    /// <summary>The plan Windows is using, as a GUID, or null when it cannot be read.</summary>
    public static string? ActiveScheme(IRegistryStore registry) =>
        registry.ReadString(RegistryHive.LocalMachine, Root, ActiveValue);

    /// <summary>The plan's current AC value for one setting, or null when it is not there.</summary>
    public static int? ReadAcValue(IRegistryStore registry, string subgroup, string setting)
    {
        var scheme = ActiveScheme(registry);
        if (string.IsNullOrWhiteSpace(scheme)) return null;
        // The per-plan override exists only once something has changed the setting. On a plan that
        // was never touched the value lives in the setting's own default table, so reading only the
        // override would report every power setting as unreadable on a healthy machine.
        var overridden = registry.ReadDword(RegistryHive.LocalMachine, Root + "\\" + scheme + "\\" + subgroup + "\\" + setting, "ACSettingIndex");
        if (overridden is not null) return overridden;
        return registry.ReadDword(RegistryHive.LocalMachine,
            DefaultsRoot + "\\" + subgroup + "\\" + setting + "\\DefaultPowerSchemeValues\\" + scheme,
            "ACSettingIndex");
    }

    /// <summary>Writes one AC value on the active plan, by GUID, so no localised name is involved.</summary>
    public static void WriteAcValue(IProcessRunner runner, string subgroup, string setting, int value)
    {
        var result = runner.Capture("powercfg.exe", "/SETACVALUEINDEX SCHEME_CURRENT " + subgroup + " " + setting + " " + value, 8000);
        if (result.ExitCode != 0) throw new InvalidOperationException(result.Output.Trim());
    }

    /// <summary>Makes the values just written take effect on the running plan.</summary>
    public static void ActivateCurrent(IProcessRunner runner)
    {
        var result = runner.Capture("powercfg.exe", "/SETACTIVE SCHEME_CURRENT", 8000);
        if (result.ExitCode != 0) throw new InvalidOperationException(result.Output.Trim());
    }
}
