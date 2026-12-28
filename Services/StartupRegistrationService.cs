using System.Diagnostics;
using GameLagDoctor.Infrastructure;

namespace GameLagDoctor.Services;

/// <summary>
/// The optional start-with-Windows entry. It is a per-user logon scheduled task with highest
/// privileges, not a value under the Run key: the app requires administrator, so a Run value
/// pointing at it would raise a UAC prompt at every sign-in and would not start at all for a
/// standard user. The task runs at logon with the elevation already granted to it, so the watcher
/// really does start silently, which is what the card promises. It is created and removed only by
/// its own checkbox, or by the uninstaller, and creating it needs the elevation the app already has.
/// </summary>
public sealed class StartupRegistrationService
{
    public const string TaskName = "GameLagDoctor background";

    /// <summary>The argument the app starts in when Windows launches it at sign-in.</summary>
    public const string BackgroundArgument = "--background";

    private readonly IProcessRunner processes;

    public StartupRegistrationService(IProcessRunner processes) => this.processes = processes;

    /// <summary>The executable the task points at.</summary>
    public static string? ExecutablePath
    {
        get
        {
            try { return Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName; }
            catch { return null; }
        }
    }

    public bool IsRegistered
    {
        get
        {
            var result = Query();
            return result.ExitCode == 0;
        }
    }

    /// <summary>The task's own state line, for the card: whether Windows has it and whether it is enabled.</summary>
    public string Describe()
    {
        try
        {
            var result = Query();
            if (result.ExitCode != 0) return string.Empty;
            return result.Output.Replace("\r", " ").Replace("\n", " ").Trim();
        }
        catch { return string.Empty; }
    }

    private ProcessResult Query()
    {
        try { return processes.Capture("schtasks.exe", "/Query /TN \"" + TaskName + "\" /FO LIST", 15000); }
        catch (Exception error) { return new ProcessResult(-1, error.Message); }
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
        // /RL HIGHEST is what makes it start elevated with no prompt; /SC ONLOGON runs it at sign-in
        // for this user only, because no /RU is given.
        var arguments = "/Create /TN \"" + TaskName + "\" /TR \"\\\"" + executable + "\\\" " + BackgroundArgument + "\" /SC ONLOGON /RL HIGHEST /F";
        ProcessResult result;
        try { result = processes.Capture("schtasks.exe", arguments, 30000); }
        catch (Exception failure) { error = failure.Message; return false; }
        if (result.ExitCode != 0)
        {
            error = string.IsNullOrWhiteSpace(result.Output) ? "schtasks.exe exited with " + result.ExitCode : result.Output.Trim();
            return false;
        }
        return true;
    }

    public bool Unregister(out string? error)
    {
        error = null;
        ProcessResult result;
        try { result = processes.Capture("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F", 20000); }
        catch (Exception failure) { error = failure.Message; return false; }
        if (result.ExitCode == 0) return true;
        // Nothing to remove is not a failure.
        if (result.Output.Contains("cannot find", StringComparison.OrdinalIgnoreCase) ||
            result.Output.Contains("not find the file", StringComparison.OrdinalIgnoreCase) ||
            result.Output.Contains("does not exist", StringComparison.OrdinalIgnoreCase)) return true;
        error = string.IsNullOrWhiteSpace(result.Output) ? "schtasks.exe exited with " + result.ExitCode : result.Output.Trim();
        return false;
    }
}
