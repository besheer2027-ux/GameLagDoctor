using System.Runtime.InteropServices;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Formatting;
using GameLagDoctor.Core.SelfTest;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Services;
using GameLagDoctor.UI;
using Microsoft.Win32;

namespace GameLagDoctor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // The self-test gets its own data folder, set before anything reads a path, so it can never
        // touch his real journal, profiles or settings. It is a normal folder under his local app
        // data rather than a temp one, because a run that changes the machine and then dies must
        // leave the journal recording those changes somewhere that outlives the process.
        var selfTest = args.Any(argument =>
            argument.Equals("--selftest", StringComparison.OrdinalIgnoreCase)
            || argument.Equals("--selftest-safe", StringComparison.OrdinalIgnoreCase)
            || argument.Equals("--selftest-full", StringComparison.OrdinalIgnoreCase));
        var restoreJournal = ArgumentValue(args, "--restore-journal");
        if (selfTest)
        {
            Environment.SetEnvironmentVariable("GLD_DATA_DIR", Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GameLagDoctor-SelfTest",
                "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")));
            // Settings live in the registry, which the data folder does not move, so they are pointed
            // at a throwaway key before the services are built. A check must never leave his theme,
            // language or number changed.
            AppSettings.RootKey = @"Software\GameLagDoctor\SelfTest\Settings";
        }
        if (restoreJournal is { Length: > 0 })
            Environment.SetEnvironmentVariable("GLD_DATA_DIR", restoreJournal);

        AppLog.Current.Trim();
        // The truthful operating system, from the first line of the log. Environment.OSVersion is kept
        // beside it only so a process the compatibility shim is lying to is visible here.
        var windows = WindowsVersionInfo.Read(new RegistryStore());
        AppLog.Current.Info($"start, version {typeof(AppLog).Assembly.GetName().Version}, {windows.LogLine}, 64-bit process: {Environment.Is64BitProcess}");
        if (windows.ProcessSeesOlderBuild)
            AppLog.Current.Warn($"this process is told {Environment.OSVersion.VersionString} while the kernel reports {windows.LogLine}; the manifest's supportedOS entry is not in effect");
        // A headless run never opens a dialog. The self-test runs from a console, and --restore-all
        // is started hidden by the uninstaller and waited on with no time limit: a dialog nobody can
        // see or close would hang the uninstall instead of failing. Those runs get the failure on the
        // console and in the log, which is what the caller can actually read.
        var headless = selfTest
            || restoreJournal is { Length: > 0 }
            || args.Any(argument => argument.Equals("--restore-all", StringComparison.OrdinalIgnoreCase))
            || args.Any(argument => argument.Equals("--check-updates", StringComparison.OrdinalIgnoreCase))
            || args.Any(argument => argument.Equals("--machine-report", StringComparison.OrdinalIgnoreCase));
        if (headless)
        {
            AppLog.Current.InstallUnhandledHandlers((report, error) =>
            {
                try { Console.Error.WriteLine("FAILED: " + error.Message + " (report: " + report + ")"); } catch { }
                // A headless run that dies must not leave 0 behind: the uninstaller and the build
                // runner both read this exit code to decide whether the work actually happened.
                Environment.ExitCode = 1;
            });
        }
        else
        {
            AppLog.Current.InstallUnhandledHandlers((report, error) => MessageBox.Show(
                Loc.Format(S.CrashBody, error.Message, report), S.CrashTitle, MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        var services = AppServices.Current;

        if (selfTest)
        {
            RunSelfTest(args);
            return;
        }

        // Prints what the update check sees, in one line per fact, and exits. It exists so the
        // check can be looked at without opening a window: on a machine, in a terminal, or by
        // anything that wants to know whether this build is behind. Exit code 10 means a newer
        // build is published, 0 that nothing newer was uploaded, 2 that the check could not tell.
        if (args.Any(argument => argument.Equals("--check-updates", StringComparison.OrdinalIgnoreCase)))
        {
            UseParentConsole();
            var checkedResult = services.Updates.CheckAsync().GetAwaiter().GetResult();
            Console.WriteLine("build:  " + UpdateService.CurrentVersion.ToString(3) + " · " + (BuildStamp.TimeUtc?.ToString("u") ?? "no build time") + " · " + BuildStamp.Commit);
            Console.WriteLine("state:  " + checkedResult.State + (checkedResult.Tag is null ? string.Empty : " " + checkedResult.Tag) + (checkedResult.Detail is null ? string.Empty : " (" + checkedResult.Detail + ")"));
            Console.WriteLine("newest: " + (checkedResult.NewestUpload?.ToString("u") ?? "none") + (checkedResult.NewestAsset is null ? string.Empty : " · " + checkedResult.NewestAsset));
            Console.WriteLine("page:   " + (checkedResult.ReleaseUrl ?? UpdateService.ReleasesPage));
            Environment.ExitCode = checkedResult.State switch
            {
                UpdateState.Available => 10,
                UpdateState.UpToDate => 0,
                _ => 2
            };
            return;
        }

        // Prints the device report the window would show, and exits. It exists so what the app says
        // about a machine can be read without opening a window: on a real Windows build runner, and by
        // anyone who wants to check the report on their own PC.
        //
        // Given a path it writes the report there as well. A window-less executable has no console of
        // its own, and the console it borrows is not always the one the caller is reading - a build
        // runner that captured the process's output got nothing - so the file is the answer the caller
        // can depend on.
        if (args.Any(argument => argument.Equals("--machine-report", StringComparison.OrdinalIgnoreCase)))
        {
            var report = DeviceReportFormatter.Render(services.Hardware.ReadDeviceReport());
            var target = ArgumentValue(args, "--machine-report");
            if (target is { Length: > 0 })
            {
                try
                {
                    File.WriteAllText(target, report);
                }
                catch (Exception error)
                {
                    AppLog.Current.Error("the machine report could not be written to " + target, error);
                    Environment.ExitCode = 1;
                    return;
                }
            }
            UseParentConsole();
            Console.WriteLine(report);
            Environment.ExitCode = 0;
            return;
        }

        // Puts back what a self-test run left applied when it could not finish, using the folder it
        // printed. It exists so a crash in the middle of a machine-changing check is recoverable
        // instead of needing the settings undone by hand.
        if (restoreJournal is { Length: > 0 })
        {
            UseParentConsole();
            var left = services.Performance.RestoreEverything();
            Console.WriteLine(left == 0
                ? "everything the journal held was put back"
                : left + " settings could not be put back and stay in " + AppPaths.JournalFile);
            Environment.ExitCode = left == 0 ? 0 : 1;
            return;
        }

        // --restore-all puts back everything the journal holds and exits. The uninstaller runs it,
        // so removing the app never leaves a power plan, a priority or a paused service behind.
        if (args.Any(argument => argument.Equals("--restore-all", StringComparison.OrdinalIgnoreCase)))
        {
            RestoreEverything(services);
            return;
        }

        services.LoadPreferences();
        AppTheme.Load(services.Settings.Theme);
        ApplicationConfiguration.Initialize();

        // One copy per user. The copy that already runs is asked to show its window, so a second
        // launch never starts a second watcher that would apply the same profile twice.
        using var instance = new SingleInstance();
        if (!instance.IsFirst)
        {
            SingleInstance.SignalExisting();
            return;
        }

        // A session that a crash or a forced shutdown left applied is put back once, here, before
        // either window exists. Doing it from the window would undo a live session every time the
        // window is opened from the tray.
        var leftBehind = services.Performance.RestorePending();
        if (leftBehind > 0)
            AppLog.Current.Warn($"startup restore left {leftBehind} settings that could not be put back; they stay in the journal");

        // 1.9.x wrote a Run value that raises a UAC prompt at every sign-in. It is looked for once,
        // and only removed when it really is this app's own old entry, so a value he makes himself
        // later is left alone.
        if (!services.Settings.LegacyRunValueChecked)
        {
            services.Startup.RemoveLegacyRunValue();
            services.Settings.LegacyRunValueChecked = true;
        }

        // The overlay exists from startup in both modes, so its two hotkeys work before it is ever
        // shown, and a panel he left on comes back on.
        OverlayHost.Current.EnsureCreated();

        if (args.Any(argument => argument.Equals(StartupRegistrationService.BackgroundArgument, StringComparison.OrdinalIgnoreCase)))
        {
            var background = new BackgroundContext();
            instance.Listen(background.RequestWindow, background.RequestExitWithoutRestore);
            AppLog.Current.Info("running in the background");
            Application.Run(background);
            AppLog.Current.Info("exit (background)");
            return;
        }

        var splash = new SplashForm();
        splash.Show();
        var entrance = DateTime.UtcNow.AddMilliseconds(800);
        while (DateTime.UtcNow < entrance)
        {
            Application.DoEvents();
            Thread.Sleep(15);
        }

        var main = new MainForm { Opacity = 0 };
        main.Show();
        instance.Listen(
            () =>
            {
                try
                {
                    main.BeginInvoke((Action)(() =>
                    {
                        main.Show();
                        if (main.WindowState == FormWindowState.Minimized) main.WindowState = FormWindowState.Normal;
                        main.Activate();
                    }));
                }
                catch { }
            },
            () =>
            {
                // Another copy is restoring the journal; this one stops without touching it.
                try
                {
                    main.BeginInvoke((Action)(() =>
                    {
                        main.SkipRestoreOnClose = true;
                        main.Close();
                    }));
                }
                catch { }
            });
        for (var step = 0; step <= 12; step++)
        {
            main.Opacity = step / 12.0;
            Application.DoEvents();
            Thread.Sleep(20);
        }
        splash.Close();
        Application.Run(main);
        AppLog.Current.Info("exit");
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);

    /// <summary>
    /// The headless self-test: real services, a throwaway data folder, one line per check, and a
    /// non-zero exit code when anything failed, so CI can refuse a build that does not work.
    /// </summary>
    private static void RunSelfTest(string[] args)
    {
        UseParentConsole();

        var code = 2;
        try
        {
            code = new SelfTestRunner().Run(args);
        }
        catch (Exception error)
        {
            AppLog.Current.Error("the self-test crashed", error);
            Console.WriteLine("FAIL  the self-test crashed: " + error);
        }
        finally
        {
            FinishSelfTest();
        }
        Environment.ExitCode = code;
    }

    /// <summary>
    /// A window-less build has no console of its own; borrow the parent's when there is one. Never
    /// when the output is already redirected: that pipe or file is the caller's, and attaching a
    /// console must not take its place.
    /// </summary>
    private static void UseParentConsole()
    {
        try
        {
            if (!Console.IsOutputRedirected) AttachConsole(-1);
            var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            Console.SetOut(output);
        }
        catch { }
    }

    /// <summary>
    /// Cleans up after a self-test, but only what is safe to remove. A journal that still holds
    /// entries records changes that are still applied to this machine, so it is left where it is and
    /// its path printed, together with the command that puts those changes back. The throwaway
    /// settings key goes either way: it holds nothing that was ever applied.
    /// </summary>
    private static void FinishSelfTest()
    {
        var remaining = 0;
        try { remaining = AppServices.Current.Journal.Count; } catch { }

        try
        {
            var registry = new RegistryStore();
            if (registry.KeyExists(RegistryHive.CurrentUser, @"Software\GameLagDoctor\SelfTest"))
                registry.DeleteKey(RegistryHive.CurrentUser, @"Software\GameLagDoctor\SelfTest");
            if (registry.KeyExists(RegistryHive.LocalMachine, @"Software\GameLagDoctor\SelfTest"))
                registry.DeleteKey(RegistryHive.LocalMachine, @"Software\GameLagDoctor\SelfTest");
        }
        catch { }

        if (remaining > 0)
        {
            Console.WriteLine();
            Console.WriteLine("NOT CLEANED UP: " + remaining + " journalled changes are still applied to this machine.");
            Console.WriteLine("  journal: " + AppPaths.JournalFile);
            Console.WriteLine("  put them back with: GameLagDoctor.exe --restore-journal \"" + AppPaths.LocalFolder + "\"");
            return;
        }

        try { Directory.Delete(AppPaths.LocalFolder, true); } catch { }
    }

    /// <summary>The value that follows a switch on the command line, or null when the switch is absent.</summary>
    private static string? ArgumentValue(string[] args, string name)
    {
        for (var index = 0; index < args.Length - 1; index++)
            if (args[index].Equals(name, StringComparison.OrdinalIgnoreCase)) return args[index + 1];
        return null;
    }

    /// <summary>
    /// Restores the whole journal and exits. The exit code says what happened, because the
    /// uninstaller cannot read a log: 0 means everything was put back, 1 means some settings
    /// could not be and are still in the journal, 2 means the restore itself failed.
    /// </summary>
    private static void RestoreEverything(AppServices services)
    {
        try
        {
            // The running copy must stop first: two processes restoring the same journal would
            // each work from their own copy of it.
            using var instance = new SingleInstance();
            if (!instance.IsFirst)
            {
                SingleInstance.SignalExit();
                if (!instance.TryTakeOver(TimeSpan.FromSeconds(15)))
                {
                    AppLog.Current.Warn("restore-all: another copy of the app is still running, so nothing was changed");
                    Environment.ExitCode = 2;
                    return;
                }
            }

            // Everything, boot entry included: the app is being removed, so nothing may remain applied.
            var remaining = services.Performance.RestoreEverything();
            if (remaining == 0)
            {
                AppLog.Current.Info("restore-all: everything in the journal was put back");
                Environment.ExitCode = 0;
            }
            else
            {
                AppLog.Current.Warn($"restore-all: {remaining} settings could not be put back and stay in the journal");
                Environment.ExitCode = 1;
            }
        }
        catch (Exception error)
        {
            AppLog.Current.Error("restore-all failed", error);
            Environment.ExitCode = 2;
        }
    }
}
