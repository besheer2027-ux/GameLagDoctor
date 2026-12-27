using System.Diagnostics;
using GameLagDoctor.Infrastructure;
using Microsoft.Win32;

namespace GameLagDoctor.Services;

/// <summary>
/// The optional start-with-Windows entry for the background watcher. It is one value under the
/// current user's Run key, pointing at this executable with the background argument, so it needs
/// no elevation and no installer, and removing it is the same single value.
/// </summary>
public sealed class StartupRegistrationService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "GameLagDoctor";

    /// <summary>The argument the app starts in when Windows launches it at sign-in.</summary>
    public const string BackgroundArgument = "--background";

    private readonly IRegistryStore registry;

    public StartupRegistrationService(IRegistryStore registry) => this.registry = registry;

    public string? RegisteredCommand => registry.ReadString(RegistryHive.CurrentUser, RunKey, ValueName);

    public bool IsRegistered => !string.IsNullOrWhiteSpace(RegisteredCommand);

    /// <summary>The executable this entry would point at.</summary>
    public static string? ExecutablePath
    {
        get
        {
            try { return Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName; }
            catch { return null; }
        }
    }

    public bool Register(out string? error)
    {
        error = null;
        var executable = ExecutablePath;
        if (string.IsNullOrWhiteSpace(executable))
        {
            error = "the path of the running program could not be read";
            return false;
        }
        var command = "\"" + executable + "\" " + BackgroundArgument;
        if (!registry.WriteString(RegistryHive.CurrentUser, RunKey, ValueName, command))
        {
            error = "Windows refused the write to " + RunKey;
            return false;
        }
        return true;
    }

    public bool Unregister(out string? error)
    {
        error = null;
        if (!registry.DeleteValue(RegistryHive.CurrentUser, RunKey, ValueName))
        {
            error = "Windows refused to remove the value from " + RunKey;
            return false;
        }
        return true;
    }
}
