using System.Diagnostics;
using System.Security.Principal;
using GameLagDoctor.Core.Journal;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;
using GameLagDoctor.Services;
using Microsoft.Win32;

namespace GameLagDoctor.Core.SelfTest;

/// <summary>
/// The checks a static read cannot do: they run the real services, against a throwaway data folder
/// and throwaway registry keys, print one line per check, and exit non-zero if anything failed.
///
/// Two modes. Safe mode is the default and is the only one the shipped exe runs: it touches nothing
/// on the machine outside its own throwaway keys. Full mode (--selftest-full) additionally runs a
/// real session, which changes the power plan, a process priority, three services and four registry
/// switches, and then puts them back; it is only for someone who knows that.
///
/// A check that cannot run says so on a SKIP line. A skipped capture check fails the run, because a
/// build whose capture never started has not been tested at all; --require-all fails on any skip.
/// </summary>
public sealed class SelfTestRunner
{
    private readonly AppServices services = AppServices.Current;
    private readonly List<string> skippedChecks = new();
    private bool machineChangesAllowed;
    private bool requireAll;
    private int passed;
    private int failed;

    private const string ProbeKey = @"Software\GameLagDoctor\SelfTest";
    private const string SettingsPrefix = @"Software\GameLagDoctor\SelfTest";

    public int Run(string[] args)
    {
        machineChangesAllowed = args.Any(argument => argument.Equals("--selftest-full", StringComparison.OrdinalIgnoreCase));
        requireAll = args.Any(argument => argument.Equals("--require-all", StringComparison.OrdinalIgnoreCase));

        Console.WriteLine("GameLagDoctor self-test");
        Console.WriteLine("  data folder:  " + AppPaths.LocalFolder);
        Console.WriteLine("  journal:      " + AppPaths.JournalFile);
        Console.WriteLine("  settings key: HKCU\\" + AppSettings.RootKey);
        Console.WriteLine("  elevated:     " + (IsElevated() ? "yes" : "no"));
        Console.WriteLine("  version:      " + typeof(SelfTestRunner).Assembly.GetName().Version);
        Console.WriteLine("  mode:         " + (machineChangesAllowed
            ? "full, the session check changes the power plan, a priority, three services and four registry switches, then puts them back"
            : "safe, nothing on this machine is changed; pass --selftest-full for the session check"));
        Console.WriteLine();

        Run("journal: every change kind has exactly one restorer", JournalDispatch);
        Run("journal: entries survive a write and reload", JournalOnDisk);
        Run("registry: a journalled value comes back", RegistryRestore);
        Run("registry: the machine hive comes back", MachineRegistryRestore);
        Run("session: a real session changes the machine and puts it back", FullSession);
        Run("capture: stop then start immediately still captures frames", CaptureLifecycle);
        Run("capture: a silent target falls back to every application", CaptureFallback);
        Run("machine: the operating system is named from its build, not from ProductName", WindowsVersionOnThisMachine);
        Run("machine: the build-to-name rule, on the machines this one is not", WindowsVersionDerivation);
        Run("localisation: both files load, same keys, no empty text", Localisation);
        Run("settings: write, reload, read back", Settings);

        Console.WriteLine();
        Console.WriteLine($"passed {passed}, failed {failed}, skipped {skippedChecks.Count}");
        if (skippedChecks.Count > 0) Console.WriteLine("skipped: " + string.Join("; ", skippedChecks));

        if (failed > 0)
        {
            Console.WriteLine("RESULT: FAILED, " + failed + " check" + (failed == 1 ? "" : "s") + " failed");
            return 1;
        }

        var captureSkipped = skippedChecks.Any(name => name.StartsWith("capture:", StringComparison.Ordinal));
        if (captureSkipped)
        {
            Console.WriteLine("RESULT: FAILED, a capture check could not run, so the capture has not been tested");
            return 1;
        }

        if (requireAll && skippedChecks.Count > 0)
        {
            Console.WriteLine("RESULT: FAILED, --require-all was given and " + skippedChecks.Count + " check" + (skippedChecks.Count == 1 ? " was" : "s were") + " skipped");
            return 1;
        }

        Console.WriteLine(skippedChecks.Count == 0
            ? "RESULT: PASSED, every check ran"
            : "RESULT: PASSED, with " + skippedChecks.Count + " check" + (skippedChecks.Count == 1 ? "" : "s") + " skipped");
        return 0;
    }

    private void Run(string name, Func<(bool Ok, string Detail)> check)
    {
        try
        {
            var (ok, detail) = check();
            if (ok)
            {
                passed++;
                Console.WriteLine("PASS  " + name + (detail.Length > 0 ? "  (" + detail + ")" : string.Empty));
            }
            else
            {
                failed++;
                Console.WriteLine("FAIL  " + name + "  " + detail);
            }
        }
        catch (SkipException skip)
        {
            skippedChecks.Add(name);
            Console.WriteLine("SKIP  " + name + "  " + skip.Message);
        }
        catch (Exception error)
        {
            failed++;
            Console.WriteLine("FAIL  " + name + "  " + error.GetType().Name + ": " + error.Message);
        }
    }

    // ---------------------------------------------------------------- machine facts

    /// <summary>
    /// The bug this check exists for: a Windows 11 machine was reported as Windows 10, because the
    /// registry's ProductName still says Windows 10 on Windows 11 and the app printed it as it found
    /// it. This reads the real machine, so it fails on any machine where the naming slips back.
    /// </summary>
    private (bool, string) WindowsVersionOnThisMachine()
    {
        var windows = WindowsVersionInfo.Read(services.Registry);
        if (windows.Build <= 0) return (false, "no build number could be read from the kernel");
        if (!windows.DisplayName.StartsWith("Windows", StringComparison.Ordinal))
            return (false, "the name is not a Windows name: " + windows.DisplayName);

        const string versionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        var productName = services.Registry.ReadString(RegistryHive.LocalMachine, RegistryView.Registry64, versionKey, "ProductName")
                          ?? services.Registry.ReadString(RegistryHive.LocalMachine, RegistryView.Registry32, versionKey, "ProductName");
        var detail = windows.LogLine + "; ProductName says " + (productName ?? "(nothing)")
                     + "; this process reports " + Environment.OSVersion.VersionString;

        if (windows.ProcessSeesOlderBuild)
            return (false, "this process is told an older build than the kernel reports, so the manifest's supportedOS entry is not in effect: " + detail);
        if (windows.IsWindows11 && productName is not null && productName.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
            return (false, "Windows 11 is being named from ProductName, which is the bug: " + detail);
        return (true, detail);
    }

    /// <summary>One machine to name, as Windows would record it.</summary>
    private sealed record VersionCase(
        int Build, int Revision, string? ProductName, string? EditionId,
        string? DisplayVersion, string? ReleaseId, int ProductType, string Name, string? Release);

    /// <summary>
    /// The naming rule run against machines this one is not: a Windows 11 build whose ProductName still
    /// says Windows 10, a Windows 10 machine, a server, and a build with no release name recorded.
    /// </summary>
    private static (bool, string) WindowsVersionDerivation()
    {
        var cases = new[]
        {
            new VersionCase(22631, 4317, "Windows 10 Pro", "Professional", "23H2", "23H2", 1, "Windows 11 Pro", "23H2"),
            new VersionCase(26100, 1742, "Windows 10 Pro", "Professional", "24H2", "24H2", 1, "Windows 11 Pro", "24H2"),
            new VersionCase(26200, 0, "Windows 10 Home", "Core", "25H2", "25H2", 1, "Windows 11 Home", "25H2"),
            new VersionCase(19045, 5000, "Windows 10 Pro", "Professional", "22H2", "22H2", 1, "Windows 10 Pro", "22H2"),
            // Nothing records the release name: it comes from the build, and an unknown build gets none.
            new VersionCase(22631, 0, "Windows 10 Pro", "Professional", null, null, 1, "Windows 11 Pro", "23H2"),
            new VersionCase(22621, 0, "Windows 10 Pro", null, null, null, 1, "Windows 11 Pro", "22H2"),
            new VersionCase(20348, 0, "Windows Server 2022 Standard", "ServerStandard", null, null, 3, "Windows Server 2022 Standard", null),
            new VersionCase(22000, 0, "Windows 10 Pro", "Professional", "", "", 1, "Windows 11 Pro", "21H2"),
            // Older Windows names itself, and the edition word is Windows' own: 7 says Professional.
            new VersionCase(7601, 0, "Windows 7 Ultimate", null, null, null, 1, "Windows 7 Ultimate", null),
            new VersionCase(7601, 0, null, null, null, null, 1, "Windows 7", null),
            new VersionCase(9200, 0, null, null, null, null, 1, "Windows 8", null),
            new VersionCase(9600, 0, "Windows 8.1 Pro", null, null, null, 1, "Windows 8.1 Pro", null),
            // A server with no readable name is named from its build, and keeps the Server name.
            new VersionCase(14393, 0, "Windows Server 2016 Datacenter", null, null, null, 3, "Windows Server 2016 Datacenter", null),
            new VersionCase(20348, 0, null, null, null, null, 3, "Windows Server 2022", null),
            new VersionCase(25398, 0, null, null, null, null, 3, "Windows Server, version 23H2", null),
            new VersionCase(26100, 34034, "Windows Server 2025 Datacenter", null, null, null, 3, "Windows Server 2025 Datacenter", null),
            // A build above everything Microsoft has shipped: no family is claimed.
            new VersionCase(30000, 0, null, null, null, null, 1, "Windows", null),
            new VersionCase(29000, 0, "Windows 12 Pro", null, null, null, 1, "Windows 12 Pro", null)
        };

        var failures = new List<string>();
        foreach (var item in cases)
        {
            var described = WindowsVersionInfo.Describe(10, 0, item.Build, item.Revision, item.ProductName,
                item.EditionId, item.DisplayVersion, item.ReleaseId, item.ProductType);
            if (described.DisplayName == item.Name && described.Release == item.Release) continue;
            failures.Add("build " + item.Build + " gave " + described.DisplayName + " / "
                         + (described.Release ?? "no release") + ", expected " + item.Name + " / " + (item.Release ?? "no release"));
        }

        return failures.Count == 0
            ? (true, cases.Length + " cases: Windows 11 named from build 22631 while ProductName says Windows 10, Windows 7, 8 and 8.1 by their own names, servers by their own names, and an unknown build named nothing")
            : (false, string.Join("; ", failures));
    }

    private sealed class SkipException : Exception
    {
        public SkipException(string message) : base(message) { }
    }

    private static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    // ---------------------------------------------------------------- journal

    private (bool, string) JournalDispatch()
    {
        var kinds = Enum.GetValues<ChangeKind>();
        var unclaimed = new List<string>();
        var doubled = new List<string>();
        foreach (var kind in kinds)
        {
            var count = services.Journal.RestorerCount(kind);
            if (count == 0) unclaimed.Add(kind.ToString());
            else if (count > 1) doubled.Add(kind + "×" + count);
        }
        if (unclaimed.Count > 0) return (false, "no restorer for " + string.Join(", ", unclaimed));
        if (doubled.Count > 0) return (false, "claimed twice: " + string.Join(", ", doubled));

        // A kind having a restorer is not the same as that restorer restoring anything: call one and
        // look at the registry afterwards, which is the only part of the claim worth anything.
        var restorer = services.Journal.RestorerFor(ChangeKind.AppRegistry);
        if (restorer is null) return (false, "the registry restorer could not be resolved, so it was not called");
        var name = "probe-dispatch-" + Guid.NewGuid().ToString("n");
        try
        {
            if (!services.Registry.WriteString(RegistryHive.CurrentUser, ProbeKey, name, "applied"))
                return (false, "the probe value could not be written, so the restorer could not be tried");
            restorer.Restore(new JournalEntry
            {
                Kind = ChangeKind.AppRegistry,
                Target = "CurrentUser\\" + ProbeKey,
                Name = name,
                Existed = false,
                ValueKind = JournalValueKind.String
            });
            var left = services.Registry.ReadString(RegistryHive.CurrentUser, ProbeKey, name);
            if (left is not null) return (false, "the registry restorer left the probe value behind: " + left);
        }
        finally
        {
            try { services.Registry.DeleteValue(RegistryHive.CurrentUser, ProbeKey, name); } catch { }
        }

        return (true, kinds.Length + " kinds, one restorer each, and the registry restorer removed a value it was given");
    }

    private (bool, string) JournalOnDisk()
    {
        var path = Path.Combine(AppPaths.LocalFolder, "selftest-journal.json");
        if (File.Exists(path)) File.Delete(path);
        var journal = new ChangeJournalService(path);
        journal.ActiveSession = "selftest-session";
        foreach (var kind in Enum.GetValues<ChangeKind>())
        {
            journal.Record(new JournalEntry
            {
                Kind = kind,
                Target = "selftest-target",
                Name = kind.ToString(),
                Existed = true,
                PreviousValue = "previous",
                AppliedValue = "applied"
            });
        }
        var written = journal.Count;

        var reloaded = new ChangeJournalService(path);
        var entries = reloaded.Snapshot();
        var stamped = entries.Count(entry => entry.Session == "selftest-session");
        var withValues = entries.Count(entry => entry.PreviousValue == "previous" && entry.AppliedValue == "applied");
        try { File.Delete(path); } catch { }

        var expected = Enum.GetValues<ChangeKind>().Length;
        if (written != expected) return (false, $"wrote {written} entries, expected {expected}");
        if (entries.Count != written) return (false, $"reloaded {entries.Count} entries, wrote {written}");
        if (stamped != written) return (false, $"{stamped} of {written} entries kept their session stamp");
        if (withValues != written) return (false, $"{withValues} of {written} entries kept their values");
        return (true, written + " entries round-tripped through the file");
    }

    /// <summary>
    /// A value the user hive had before must come back, and a value that did not exist must be
    /// removed again. Both are proved by reading the registry, and everything this creates is
    /// removed afterwards, including the key itself when this run created it.
    /// </summary>
    private (bool, string) RegistryRestore()
    {
        var name = "probe-" + Guid.NewGuid().ToString("n");
        var addedName = "probe-new-" + Guid.NewGuid().ToString("n");
        var hadKey = services.Registry.KeyExists(RegistryHive.CurrentUser, ProbeKey);
        try
        {
            if (!services.Registry.WriteString(RegistryHive.CurrentUser, ProbeKey, name, "before"))
                throw new SkipException("the throwaway key could not be written, so the check was skipped");

            services.Journal.Record(new JournalEntry
            {
                Kind = ChangeKind.AppRegistry,
                Target = "CurrentUser\\" + ProbeKey,
                Name = name,
                Existed = true,
                PreviousValue = "before",
                ValueKind = JournalValueKind.String
            });
            services.Registry.WriteString(RegistryHive.CurrentUser, ProbeKey, name, "after");
            var changed = services.Registry.ReadString(RegistryHive.CurrentUser, ProbeKey, name);
            if (changed != "after") return (false, "the probe value was not written, got " + (changed ?? "(missing)"));

            var failedCount = services.Journal.RestoreAll();
            var restored = services.Registry.ReadString(RegistryHive.CurrentUser, ProbeKey, name);
            if (failedCount != 0) return (false, failedCount + " entries could not be restored");
            if (restored != "before") return (false, "the previous value did not come back, got " + (restored ?? "(missing)"));
            if (services.Journal.Count != 0) return (false, "the journal still holds " + services.Journal.Count + " entries after a clean restore");

            // A value that did not exist before must be removed again.
            services.Journal.Record(new JournalEntry
            {
                Kind = ChangeKind.AppRegistry,
                Target = "CurrentUser\\" + ProbeKey,
                Name = addedName,
                Existed = false,
                ValueKind = JournalValueKind.String
            });
            services.Registry.WriteString(RegistryHive.CurrentUser, ProbeKey, addedName, "temporary");
            var removeFailed = services.Journal.RestoreAll();
            var gone = services.Registry.ReadString(RegistryHive.CurrentUser, ProbeKey, addedName);
            if (removeFailed != 0) return (false, removeFailed + " entries could not be removed");
            if (gone is not null) return (false, "a value with no previous state was left behind: " + gone);

            return (true, "an existing value came back and an absent one was removed");
        }
        finally
        {
            CleanUpProbeKey(hadKey, name, addedName);
        }
    }

    /// <summary>The machine hive is a separate restorer and needs elevation, so it is its own check.</summary>
    private (bool, string) MachineRegistryRestore()
    {
        if (!IsElevated())
            throw new SkipException("the machine hive needs elevation, which this process does not have");

        var name = "probe-machine-" + Guid.NewGuid().ToString("n");
        var hadKey = services.Registry.KeyExists(RegistryHive.LocalMachine, ProbeKey);
        try
        {
            if (!services.Registry.WriteString(RegistryHive.LocalMachine, ProbeKey, name, "before"))
                return (false, "the machine-hive probe value could not be written");

            services.Journal.Record(new JournalEntry
            {
                Kind = ChangeKind.RegistryValue,
                Target = ProbeKey,
                Name = name,
                Existed = true,
                PreviousValue = "before",
                ValueKind = JournalValueKind.String
            });
            services.Registry.WriteString(RegistryHive.LocalMachine, ProbeKey, name, "after");
            var failedCount = services.Journal.RestoreAll();
            var restored = services.Registry.ReadString(RegistryHive.LocalMachine, ProbeKey, name);
            if (failedCount != 0) return (false, failedCount + " machine-hive entries could not be restored");
            if (restored != "before") return (false, "the machine-hive value did not come back, got " + (restored ?? "(missing)"));
            return (true, "an existing machine-hive value came back");
        }
        finally
        {
            try
            {
                services.Registry.DeleteValue(RegistryHive.LocalMachine, ProbeKey, name);
                if (!hadKey && services.Registry.SubKeyNames(RegistryHive.LocalMachine, ProbeKey).Count == 0)
                    services.Registry.DeleteKey(RegistryHive.LocalMachine, ProbeKey);
            }
            catch { }
        }
    }

    private void CleanUpProbeKey(bool hadKey, params string[] names)
    {
        try
        {
            foreach (var name in names) services.Registry.DeleteValue(RegistryHive.CurrentUser, ProbeKey, name);
            // Anything else a probe left behind, so a failed run does not accumulate values.
            foreach (var name in services.Registry.ValueNames(RegistryHive.CurrentUser, ProbeKey))
                if (name.StartsWith("probe", StringComparison.OrdinalIgnoreCase))
                    services.Registry.DeleteValue(RegistryHive.CurrentUser, ProbeKey, name);

            if (hadKey) return;
            if (services.Registry.SubKeyNames(RegistryHive.CurrentUser, ProbeKey).Count == 0)
                services.Registry.DeleteKey(RegistryHive.CurrentUser, ProbeKey);
        }
        catch { }
    }

    // ---------------------------------------------------------------- session

    /// <summary>
    /// A real session, and the assertion the check exists for: the machine's own values, read from
    /// the registry, must be the same before the session and after the restore. The build this was
    /// written for emptied its journal while the registry switches and power settings stayed changed,
    /// so bookkeeping alone (remaining 0, after 0) would have passed it.
    /// </summary>
    private (bool, string) FullSession()
    {
        if (!machineChangesAllowed)
            throw new SkipException("safe mode: this check changes the power plan, a process priority, three services and four registry switches, so it runs only with --selftest-full");
        if (services.Performance.IsActive)
            throw new SkipException("a session is already running, so the check was skipped rather than disturbing it");

        var before = ReadMachineState();
        var process = Process.GetCurrentProcess();
        var target = new ProcessInfoItem(process.Id, process.ProcessName, process.MainModule?.FileName, 0);

        var messages = services.Performance.Start(target, preferGpu: false, duration: null);
        var applied = ReadMachineState();
        var entries = services.Journal.Snapshot();
        var untagged = entries.Count(entry => string.IsNullOrEmpty(entry.Session));
        var kinds = entries.Select(entry => entry.Kind).Distinct().OrderBy(kind => kind).ToArray();
        var remaining = services.Performance.Restore();
        var after = ReadMachineState();

        if (entries.Count == 0) return (false, "the session recorded nothing");
        if (untagged > 0) return (false, untagged + " of " + entries.Count + " session entries carry no session id");
        if (remaining != 0) return (false, remaining + " settings could not be put back");
        if (services.Journal.Count != 0) return (false, "the journal still holds " + services.Journal.Count + " entries after the restore");

        var changed = before.Where(pair => applied.TryGetValue(pair.Key, out var value) && value != pair.Value).Select(pair => pair.Key).ToArray();
        var unreadable = before.Count(pair => pair.Value is null);
        var notRestored = before
            .Where(pair => pair.Value is not null && after.TryGetValue(pair.Key, out var value) && value != pair.Value)
            .Select(pair => pair.Key + " " + Show(pair.Value) + " -> " + Show(after[pair.Key]))
            .ToArray();
        if (notRestored.Length > 0) return (false, "these did not come back: " + string.Join("; ", notRestored));

        var detail = entries.Count + " entries across " + kinds.Length + " kinds, " + messages.Count + " messages, "
            + changed.Length + " machine values changed during the session and all of them came back";
        if (unreadable > 0) detail += ", " + unreadable + " could not be read and were not compared";
        return (true, detail);
    }

    /// <summary>The four registry switches and five power settings a session changes, read directly.</summary>
    private Dictionary<string, int?> ReadMachineState()
    {
        var state = new Dictionary<string, int?>(StringComparer.Ordinal);
        foreach (var (key, hive, path, name, _) in MaximumPerformanceService.MachineSwitches)
            state["registry " + key] = services.Registry.ReadDword(hive, path, name);
        foreach (var (subgroup, setting, key, _) in MaximumPerformanceService.PowerSettings)
            state["power " + key] = PowerScheme.ReadAcValue(services.Registry, subgroup, setting);
        return state;
    }

    private static string Show(int? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "(unreadable)";

    // ---------------------------------------------------------------- capture

    /// <summary>
    /// PresentMon is started with the app's own session name, so a capture check while the app is
    /// running would stop the capture the user is watching. Better to say so than to do it.
    /// </summary>
    private static void EnsureNoOtherCopyIsRunning()
    {
        var current = Process.GetCurrentProcess();
        var others = Process.GetProcessesByName(current.ProcessName).Where(process => process.Id != current.Id).ToArray();
        try
        {
            if (others.Length > 0)
                throw new SkipException("another copy of the app is running, and a capture check would stop its capture session");
        }
        finally
        {
            foreach (var process in others) process.Dispose();
        }
    }

    private (bool, string) CaptureLifecycle()
    {
        EnsureNoOtherCopyIsRunning();
        var presenter = FindPresenter();
        if (presenter is null)
            throw new SkipException("no process that presents frames is running here, so there is nothing to capture");

        if (!services.Frames.Start(presenter.Value.Id, presenter.Value.Name, out var firstError, out _))
            throw new SkipException("PresentMon could not start here: " + Loc.T(firstError ?? "CaptureFailed"));
        var first = WaitForFrames(TimeSpan.FromSeconds(10));
        services.Frames.Stop();

        // The point of the check: starting again immediately must not be killed by the first cleanup.
        if (!services.Frames.Start(presenter.Value.Id, presenter.Value.Name, out var secondError, out _))
            return (false, "the second start failed: " + Loc.T(secondError ?? "CaptureFailed"));
        var second = WaitForFrames(TimeSpan.FromSeconds(10));
        var state = services.Frames.Snapshot().State;
        services.Frames.Stop();

        if (first == 0) return (false, "the first capture of " + presenter.Value.Name + " produced no frames, so the restart was not judged");
        if (second == 0) return (false, "the second capture produced no frames after an immediate restart, state " + state);
        return (true, presenter.Value.Name + ": " + first + " frames, then " + second + " after a stop and an immediate start");
    }

    private (bool, string) CaptureFallback()
    {
        EnsureNoOtherCopyIsRunning();
        // This process is a console app: it presents no frames, so a capture aimed at it produces
        // nothing, which is exactly the case that has to ask for the fallback.
        var process = Process.GetCurrentProcess();
        if (!services.Frames.Start(process.Id, process.ProcessName, out var error, out _))
            throw new SkipException("PresentMon could not start here: " + Loc.T(error ?? "CaptureFailed"));

        var requested = false;
        var waited = 0;
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && !requested)
        {
            Thread.Sleep(400);
            waited += 400;
            services.Frames.Snapshot();
            requested = services.Frames.TakeFallbackRequest();
        }

        if (!requested)
        {
            services.Frames.Stop();
            return (false, "a targeted capture that produced nothing never asked to fall back");
        }

        if (!services.Frames.StartFollowingEverything(out var followError, out _))
        {
            services.Frames.Stop();
            return (false, "the fallback capture did not start: " + Loc.T(followError ?? "CaptureFailed"));
        }
        var frames = WaitForFrames(TimeSpan.FromSeconds(10));
        var state = services.Frames.Snapshot().State;
        services.Frames.Stop();

        if (frames == 0) return (false, "the fallback capture started but produced no frames, state " + state);
        return (true, "asked to fall back after " + (waited / 1000.0).ToString("0.0") + "s, then captured " + frames + " frames");
    }

    /// <summary>A process that presents frames on any Windows desktop. The compositor always does.</summary>
    private static (int Id, string Name)? FindPresenter()
    {
        foreach (var name in new[] { "dwm", "explorer" })
        {
            var matches = Process.GetProcessesByName(name);
            try
            {
                foreach (var process in matches)
                {
                    try { return (process.Id, process.ProcessName); } catch { }
                }
            }
            finally
            {
                foreach (var process in matches) process.Dispose();
            }
        }
        return null;
    }

    private int WaitForFrames(TimeSpan limit)
    {
        var deadline = DateTime.UtcNow + limit;
        var frames = 0;
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(400);
            frames = services.Frames.Snapshot().Frames.FrameCount;
            if (frames > 0) return frames;
        }
        return frames;
    }

    // ---------------------------------------------------------------- text and settings

    private (bool, string) Localisation()
    {
        var localisation = LocalizationService.Current;
        // Two empty dictionaries compare equal, so a build that shipped no text at all would pass a
        // comparison of them. The counts are the check that the files actually loaded.
        if (localisation.EnglishCount == 0) return (false, "no English strings loaded at all");
        if (localisation.ArabicCount == 0) return (false, "no Arabic strings loaded at all");

        var missing = localisation.MissingInEitherLanguage();
        if (missing.Count > 0) return (false, missing.Count + " keys missing from one language: " + string.Join(", ", missing.Take(8)));
        var empty = localisation.EmptyValues();
        if (empty.Count > 0) return (false, empty.Count + " empty values: " + string.Join(", ", empty.Take(8)));
        var placeholders = localisation.PlaceholderMismatches();
        if (placeholders.Count > 0) return (false, placeholders.Count + " keys with different placeholder counts: " + string.Join(", ", placeholders.Take(8)));
        return (true, localisation.EnglishCount + " English and " + localisation.ArabicCount + " Arabic strings, matching keys and placeholders");
    }

    private (bool, string) Settings()
    {
        // The settings live in the registry, which the throwaway data folder does not move. Writing
        // them to his real key would leave him with a test theme, Arabic and a test number if this
        // process died in the middle, so the check refuses to run unless the key was redirected.
        if (!AppSettings.RootKey.StartsWith(SettingsPrefix, StringComparison.OrdinalIgnoreCase))
            throw new SkipException("settings would be written to the real key (" + AppSettings.RootKey + "), so the check was skipped");

        var settings = services.Settings;
        var originalLanguage = settings.IsEnglish;
        var originalTheme = settings.Theme;
        var originalStop = settings.StopSessionAutomatically;
        var originalWhatsApp = settings.WhatsAppNumber;
        try
        {
            settings.IsEnglish = false;
            settings.Theme = "selftest-theme";
            settings.StopSessionAutomatically = false;
            settings.WhatsAppNumber = "201000000000";

            var reloaded = new AppSettings(new RegistryStore());
            if (reloaded.IsEnglish) return (false, "the language did not persist");
            if (reloaded.Theme != "selftest-theme") return (false, "the theme did not persist, got " + reloaded.Theme);
            if (reloaded.StopSessionAutomatically) return (false, "the auto-stop preference did not persist");
            if (reloaded.WhatsAppNumber != "201000000000") return (false, "the saved number did not persist, got " + reloaded.WhatsAppNumber);
            return (true, "four settings written to " + AppSettings.RootKey + ", reloaded and read back");
        }
        finally
        {
            settings.IsEnglish = originalLanguage;
            settings.Theme = originalTheme;
            settings.StopSessionAutomatically = originalStop;
            settings.WhatsAppNumber = originalWhatsApp;
        }
    }
}
