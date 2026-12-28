using System.Security.Principal;
using GameLagDoctor.Core.Journal;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;
using GameLagDoctor.Services;
using Microsoft.Win32;

namespace GameLagDoctor.Core.SelfTest;

/// <summary>
/// The checks a static read cannot do: they run the real services, against a throwaway data folder
/// and throwaway registry keys, print one line per check, and exit non-zero if anything fails.
/// A check that needs elevation says so in the output instead of passing quietly.
/// </summary>
public sealed class SelfTestRunner
{
    private readonly AppServices services = AppServices.Current;
    private int passed;
    private int failed;
    private int skipped;

    private const string ProbeKey = @"Software\GameLagDoctor\SelfTest";

    public int Run(string[] args)
    {
        Console.WriteLine("GameLagDoctor self-test");
        Console.WriteLine("  data folder: " + AppPaths.LocalFolder);
        Console.WriteLine("  elevated:    " + (IsElevated() ? "yes" : "no"));
        Console.WriteLine("  version:     " + typeof(SelfTestRunner).Assembly.GetName().Version);
        Console.WriteLine();

        Run("journal: every change kind has exactly one restorer", JournalDispatch);
        Run("journal: entries survive a write and reload", JournalOnDisk);
        Run("registry: a journalled value comes back", RegistryRestore);
        Run("session: start records against the session, stop empties it", FullSession);
        Run("capture: stop then start immediately still captures", CaptureLifecycle);
        Run("capture: a silent target falls back to every application", CaptureFallback);
        Run("localisation: both files load, same keys, no empty text", Localisation);
        Run("settings: write, reload, read back", Settings);

        Console.WriteLine();
        Console.WriteLine($"passed {passed}, failed {failed}, skipped {skipped}");
        return failed == 0 ? 0 : 1;
    }

    private void Run(string name, Func<(bool Ok, string Detail)> check)
    {
        try
        {
            var (ok, detail) = check();
            if (ok) { passed++; Console.WriteLine("PASS  " + name + (detail.Length > 0 ? "  (" + detail + ")" : string.Empty)); }
            else { failed++; Console.WriteLine("FAIL  " + name + "  " + detail); }
        }
        catch (SkipException skip) { skipped++; Console.WriteLine("SKIP  " + name + "  " + skip.Message); }
        catch (Exception error) { failed++; Console.WriteLine("FAIL  " + name + "  " + error.GetType().Name + ": " + error.Message); }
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
        return (true, kinds.Length + " kinds, one restorer each");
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

        if (written != Enum.GetValues<ChangeKind>().Length) return (false, $"wrote {written} entries, expected {Enum.GetValues<ChangeKind>().Length}");
        if (entries.Count != written) return (false, $"reloaded {entries.Count} entries, wrote {written}");
        if (stamped != written) return (false, $"{stamped} of {written} entries kept their session stamp");
        if (withValues != written) return (false, $"{withValues} of {written} entries kept their values");
        return (true, written + " entries round-tripped");
    }

    private (bool, string) RegistryRestore()
    {
        var name = "probe-" + Guid.NewGuid().ToString("n");
        var path = ProbeKey;
        var hadKey = services.Registry.KeyExists(RegistryHive.CurrentUser, path);
        try
        {
            // A value that existed before: the journal must put the old text back.
            if (!services.Registry.WriteString(RegistryHive.CurrentUser, path, name, "before"))
                throw new SkipException("the throwaway key could not be written, so the check was skipped");
            services.Journal.Record(new JournalEntry
            {
                Kind = ChangeKind.AppRegistry,
                Target = "CurrentUser\\" + path,
                Name = name,
                Existed = true,
                PreviousValue = "before",
                ValueKind = JournalValueKind.String
            });
            services.Registry.WriteString(RegistryHive.CurrentUser, path, name, "after");
            var changed = services.Registry.ReadString(RegistryHive.CurrentUser, path, name);
            var failedCount = services.Journal.RestoreAll();
            var restored = services.Registry.ReadString(RegistryHive.CurrentUser, path, name);

            if (changed != "after") return (false, "the probe value was not written, got " + (changed ?? "(missing)"));
            if (failedCount != 0) return (false, failedCount + " entries could not be restored");
            if (restored != "before") return (false, "the previous value did not come back, got " + (restored ?? "(missing)"));
            if (services.Journal.Count != 0) return (false, "the journal still holds " + services.Journal.Count + " entries after a clean restore");

            // A value that did not exist before: the journal must remove it again.
            var addedName = "probe-new-" + Guid.NewGuid().ToString("n");
            services.Journal.Record(new JournalEntry
            {
                Kind = ChangeKind.AppRegistry,
                Target = "CurrentUser\\" + path,
                Name = addedName,
                Existed = false,
                ValueKind = JournalValueKind.String
            });
            services.Registry.WriteString(RegistryHive.CurrentUser, path, addedName, "temporary");
            var removeFailed = services.Journal.RestoreAll();
            var gone = services.Registry.ReadString(RegistryHive.CurrentUser, path, addedName);
            if (removeFailed != 0) return (false, removeFailed + " entries could not be removed");
            if (gone is not null) return (false, "a value with no previous state was left behind: " + gone);

            // The network restorer owns RegistryValue and writes to the machine hive, which needs
            // elevation; it is checked only when this process has it.
            var elevated = IsElevated();
            var machineNote = elevated ? "machine hive checked" : "machine hive needs elevation, not checked";
            if (elevated)
            {
                var machineName = "probe-" + Guid.NewGuid().ToString("n");
                var machinePath = @"Software\GameLagDoctor\SelfTest";
                services.Registry.WriteString(RegistryHive.LocalMachine, machinePath, machineName, "before");
                services.Journal.Record(new JournalEntry
                {
                    Kind = ChangeKind.RegistryValue,
                    Target = machinePath,
                    Name = machineName,
                    Existed = true,
                    PreviousValue = "before",
                    ValueKind = JournalValueKind.String
                });
                services.Registry.WriteString(RegistryHive.LocalMachine, machinePath, machineName, "after");
                var machineFailed = services.Journal.RestoreAll();
                var machineValue = services.Registry.ReadString(RegistryHive.LocalMachine, machinePath, machineName);
                services.Registry.DeleteValue(RegistryHive.LocalMachine, machinePath, machineName);
                if (machineFailed != 0) return (false, machineFailed + " machine-hive entries could not be restored");
                if (machineValue != "before") return (false, "the machine-hive value did not come back, got " + (machineValue ?? "(missing)"));
            }

            return (true, "existing and absent values restored; " + machineNote);
        }
        finally
        {
            try
            {
                services.Registry.DeleteValue(RegistryHive.CurrentUser, path, name);
                if (!hadKey) services.Registry.DeleteValue(RegistryHive.CurrentUser, path, name);
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- session

    private (bool, string) FullSession()
    {
        if (services.Performance.IsActive)
            throw new SkipException("a session is already running; the check was skipped rather than disturbing it");

        var process = System.Diagnostics.Process.GetCurrentProcess();
        var target = new ProcessInfoItem(process.Id, process.ProcessName, process.MainModule?.FileName, 0);
        var messages = services.Performance.Start(target, preferGpu: false, duration: null);
        var entries = services.Journal.Snapshot();
        var untagged = entries.Count(entry => string.IsNullOrEmpty(entry.Session));
        var kinds = entries.Select(entry => entry.Kind).Distinct().OrderBy(kind => kind).ToArray();
        var remaining = services.Performance.Restore();
        var after = services.Journal.Count;

        if (entries.Count == 0) return (false, "the session recorded nothing");
        if (untagged > 0) return (false, untagged + " of " + entries.Count + " session entries carry no session id");
        if (remaining != 0) return (false, remaining + " settings could not be put back");
        if (after != 0) return (false, "the journal still holds " + after + " entries after the restore");
        return (true, entries.Count + " entries across " + kinds.Length + " kinds, all restored, " + messages.Count + " messages");
    }

    // ---------------------------------------------------------------- capture

    private (bool, string) CaptureLifecycle()
    {
        var process = System.Diagnostics.Process.GetCurrentProcess();
        if (!services.Frames.Start(process.Id, process.ProcessName, out var firstError, out _))
            throw new SkipException("PresentMon could not start here: " + firstError);

        Thread.Sleep(1200);
        services.Frames.Stop();
        // The point of the check: starting again immediately must not be killed by the first cleanup.
        if (!services.Frames.Start(process.Id, process.ProcessName, out var secondError, out _))
            return (false, "the second start failed: " + secondError);

        Thread.Sleep(2500);
        var snapshot = services.Frames.Snapshot();
        var capturing = services.Frames.IsCapturing && snapshot.State is CaptureState.Starting or CaptureState.WaitingForFrames or CaptureState.Capturing;
        services.Frames.Stop();
        return capturing
            ? (true, "second capture alive after an immediate restart, state " + snapshot.State)
            : (false, "the second capture did not survive: state " + snapshot.State + ", status " + snapshot.StatusKey);
    }

    private (bool, string) CaptureFallback()
    {
        var process = System.Diagnostics.Process.GetCurrentProcess();
        if (!services.Frames.Start(process.Id, process.ProcessName, out var error, out _))
            throw new SkipException("PresentMon could not start here: " + error);

        var requested = false;
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (DateTime.UtcNow < deadline && !requested)
        {
            Thread.Sleep(500);
            services.Frames.Snapshot();
            requested = services.Frames.TakeFallbackRequest();
        }

        if (!requested)
        {
            services.Frames.Stop();
            return (false, "a targeted capture that produced nothing never asked to fall back");
        }

        var started = services.Frames.StartFollowingEverything(out var followError, out _);
        Thread.Sleep(800);
        var state = services.Frames.Snapshot().State;
        services.Frames.Stop();
        if (!started) return (false, "the fallback capture did not start: " + followError);
        return state is CaptureState.Starting or CaptureState.WaitingForFrames or CaptureState.Capturing
            ? (true, "fell back and started, state " + state)
            : (false, "the fallback started but is in state " + state);
    }

    // ---------------------------------------------------------------- text and settings

    private (bool, string) Localisation()
    {
        var localisation = LocalizationService.Current;
        var missing = localisation.MissingInEitherLanguage();
        if (missing.Count > 0) return (false, missing.Count + " keys missing from one language: " + string.Join(", ", missing.Take(8)));
        var empty = localisation.EmptyValues();
        if (empty.Count > 0) return (false, empty.Count + " empty values: " + string.Join(", ", empty.Take(8)));
        var placeholders = localisation.PlaceholderMismatches();
        if (placeholders.Count > 0) return (false, placeholders.Count + " keys with different placeholder counts: " + string.Join(", ", placeholders.Take(8)));
        return (true, "both languages load with matching keys and placeholders");
    }

    private (bool, string) Settings()
    {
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
            return (true, "four settings written, reloaded and read back");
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
