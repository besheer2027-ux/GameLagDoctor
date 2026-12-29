using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using GameLagDoctor.Infrastructure;
using Microsoft.Win32;

namespace GameLagDoctor.Services;

/// <summary>
/// The optional start-with-Windows entry. It is a per-user logon scheduled task with the highest
/// available run level, not a value under the Run key: the app requires administrator, so a Run
/// value pointing at it raised a UAC prompt at every sign-in and did nothing at all for a standard
/// user. The task is registered from an XML definition that names this user in its logon trigger
/// and in its principal, with LogonType InteractiveToken and RunLevel HighestAvailable, which is
/// the combination that starts elevated at sign-in without a prompt.
/// </summary>
public sealed class StartupRegistrationService
{
    public const string TaskName = "GameLagDoctor background";

    /// <summary>The argument the app starts in when Windows launches it at sign-in.</summary>
    public const string BackgroundArgument = "--background";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "GameLagDoctor";

    private readonly IProcessRunner processes;
    private readonly IRegistryStore registry;
    private readonly object cacheGate = new();
    private bool? cachedRegistered;
    private DateTime cachedAt = DateTime.MinValue;
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    public StartupRegistrationService(IProcessRunner processes, IRegistryStore registry)
    {
        this.processes = processes;
        this.registry = registry;
    }

    /// <summary>The executable the task points at.</summary>
    public static string? ExecutablePath
    {
        get
        {
            try { return Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName; }
            catch { return null; }
        }
    }

    /// <summary>
    /// True when Windows has the task. The answer is cached for a short while, because asking means
    /// starting schtasks, and a page refresh used to do that twice on the UI thread.
    /// </summary>
    public bool IsRegistered
    {
        get
        {
            lock (cacheGate)
            {
                if (cachedRegistered is bool known && DateTime.UtcNow - cachedAt < CacheFor) return known;
            }
            return RefreshNow();
        }
    }

    /// <summary>
    /// The last answer Windows gave, or null when it has not been asked yet. A page reads this so
    /// it never starts schtasks on the UI thread; the refresh that fills it runs on a task.
    /// </summary>
    public bool? KnownRegistered
    {
        get { lock (cacheGate) return cachedRegistered; }
    }

    /// <summary>Asks Windows again and updates the cache. Safe to call off the UI thread.</summary>
    public bool RefreshNow()
    {
        var registered = Query().ExitCode == 0;
        lock (cacheGate) { cachedRegistered = registered; cachedAt = DateTime.UtcNow; }
        return registered;
    }

    private void Invalidate() { lock (cacheGate) { cachedRegistered = null; cachedAt = DateTime.MinValue; } }

    /// <summary>What Windows says about the task, for the card.</summary>
    public string Describe()
    {
        try
        {
            var result = Query();
            return result.ExitCode == 0 ? result.Output.Replace("\r", " ").Replace("\n", " ").Trim() : string.Empty;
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

        string? definition = null;
        try
        {
            definition = Path.Combine(Path.GetTempPath(), "GameLagDoctor-task-" + Guid.NewGuid().ToString("n") + ".xml");
            // schtasks reads a task definition as Unicode, and the file is deleted straight after.
            File.WriteAllText(definition, BuildTaskXml(executable), Encoding.Unicode);
            var result = processes.Capture("schtasks.exe", "/Create /TN \"" + TaskName + "\" /XML \"" + definition + "\" /F", 30000);
            if (result.ExitCode != 0)
            {
                error = string.IsNullOrWhiteSpace(result.Output) ? "schtasks.exe exited with " + result.ExitCode : result.Output.Trim();
                return false;
            }
        }
        catch (Exception failure)
        {
            error = failure.Message;
            return false;
        }
        finally
        {
            try { if (definition is not null) File.Delete(definition); } catch { }
        }

        // The old Run value from 1.9.x would still raise a prompt at sign-in, so it goes with it.
        RemoveLegacyRunValue();
        Invalidate();
        return true;
    }

    public bool Unregister(out string? error)
    {
        error = null;
        try
        {
            // Asked first: "no such task" is a success, and its message is localised by Windows, so
            // matching the text would fail on a non-English Windows.
            if (!RefreshNow())
            {
                RemoveLegacyRunValue();
                return true;
            }
            var result = processes.Capture("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F", 20000);
            if (result.ExitCode != 0)
            {
                error = string.IsNullOrWhiteSpace(result.Output) ? "schtasks.exe exited with " + result.ExitCode : result.Output.Trim();
                return false;
            }
            RemoveLegacyRunValue();
            Invalidate();
            return true;
        }
        catch (Exception failure)
        {
            error = failure.Message;
            return false;
        }
    }

    /// <summary>
    /// Removes the HKCU Run value earlier versions wrote. It is only removed when it is this app's
    /// own value, so nothing else is touched. Returns true when something was removed.
    /// </summary>
    public bool RemoveLegacyRunValue()
    {
        try
        {
            var existing = registry.ReadString(RegistryHive.CurrentUser, RunKey, RunValue);
            if (string.IsNullOrWhiteSpace(existing)) return false;
            // Only this app's own old entry: it has to be our executable and carry the background
            // argument. A Run value he made himself for a portable copy points somewhere else.
            var ours = ExecutablePath;
            var pointsAtUs = !string.IsNullOrWhiteSpace(ours) &&
                             existing!.Contains(ours!, StringComparison.OrdinalIgnoreCase);
            var backgroundEntry = existing!.Contains(BackgroundArgument, StringComparison.OrdinalIgnoreCase);
            if (!pointsAtUs && !backgroundEntry) return false;
            var removed = registry.DeleteValue(RegistryHive.CurrentUser, RunKey, RunValue);
            if (removed) Core.AppLog.Current.Info("removed the old start-with-Windows Run value");
            return removed;
        }
        catch { return false; }
    }

    /// <summary>
    /// The task definition. The logon trigger and the principal both carry this user's id, the
    /// principal is an interactive token at the highest available level, and there is no execution
    /// time limit, because the watcher is meant to run until sign-out.
    /// </summary>
    private static string BuildTaskXml(string executable)
    {
        var userId = string.Empty;
        try
        {
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (!string.IsNullOrWhiteSpace(sid)) userId = "<UserId>" + SecurityElement.Escape(sid) + "</UserId>";
        }
        catch { }

        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n" +
               "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n" +
               "  <RegistrationInfo>\n" +
               "    <Description>GameLagDoctor background watcher. Starts at sign-in with the highest available privileges, so it runs with no prompt.</Description>\n" +
               "  </RegistrationInfo>\n" +
               "  <Triggers>\n" +
               "    <LogonTrigger>\n" +
               "      <Enabled>true</Enabled>\n" +
               "      " + userId + "\n" +
               "    </LogonTrigger>\n" +
               "  </Triggers>\n" +
               "  <Principals>\n" +
               "    <Principal id=\"Author\">\n" +
               "      " + userId + "\n" +
               "      <LogonType>InteractiveToken</LogonType>\n" +
               "      <RunLevel>HighestAvailable</RunLevel>\n" +
               "    </Principal>\n" +
               "  </Principals>\n" +
               "  <Settings>\n" +
               "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\n" +
               "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\n" +
               "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\n" +
               "    <AllowHardTerminate>true</AllowHardTerminate>\n" +
               "    <StartWhenAvailable>true</StartWhenAvailable>\n" +
               "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\n" +
               "    <IdleSettings>\n" +
               "      <StopOnIdleEnd>false</StopOnIdleEnd>\n" +
               "      <RestartOnIdle>false</RestartOnIdle>\n" +
               "    </IdleSettings>\n" +
               "    <AllowStartOnDemand>true</AllowStartOnDemand>\n" +
               "    <Enabled>true</Enabled>\n" +
               "    <Hidden>false</Hidden>\n" +
               "    <RunOnlyIfIdle>false</RunOnlyIfIdle>\n" +
               "    <WakeToRun>false</WakeToRun>\n" +
               "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\n" +
               "    <Priority>7</Priority>\n" +
               "  </Settings>\n" +
               "  <Actions Context=\"Author\">\n" +
               "    <Exec>\n" +
               "      <Command>" + SecurityElement.Escape(executable) + "</Command>\n" +
               "      <Arguments>" + BackgroundArgument + "</Arguments>\n" +
               "    </Exec>\n" +
               "  </Actions>\n" +
               "</Task>\n";
    }
}
