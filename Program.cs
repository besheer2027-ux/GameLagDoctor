using System.Runtime.InteropServices;
using GameLagDoctor.Core;
using GameLagDoctor.Core.SelfTest;
using GameLagDoctor.Services;
using GameLagDoctor.UI;

namespace GameLagDoctor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // The self-test gets its own data folder, set before anything reads a path, so it can never
        // touch his real journal, profiles or settings.
        var selfTest = args.Any(argument => argument.Equals("--selftest", StringComparison.OrdinalIgnoreCase));
        if (selfTest)
            Environment.SetEnvironmentVariable("GLD_DATA_DIR", Path.Combine(Path.GetTempPath(), "GameLagDoctor-selftest-" + Guid.NewGuid().ToString("n")));

        AppLog.Current.Trim();
        AppLog.Current.Info($"start, version {typeof(AppLog).Assembly.GetName().Version}, {Environment.OSVersion.VersionString}, 64-bit process: {Environment.Is64BitProcess}");
        AppLog.Current.InstallUnhandledHandlers((report, error) => MessageBox.Show(
            Loc.Format(S.CrashBody, error.Message, report), S.CrashTitle, MessageBoxButtons.OK, MessageBoxIcon.Error));

        var services = AppServices.Current;

        if (selfTest)
        {
            RunSelfTest(args);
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
        try
        {
            // A window-less build has no console of its own; borrow the parent's when there is one.
            // Never when the output is already redirected: that pipe or file is the caller's, and
            // attaching a console must not take its place.
            if (!Console.IsOutputRedirected)
                AttachConsole(-1);
            var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            Console.SetOut(output);
        }
        catch { }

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
            try { Directory.Delete(AppPaths.LocalFolder, true); } catch { }
        }
        Environment.ExitCode = code;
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
