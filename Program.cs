using GameLagDoctor.Core;
using GameLagDoctor.Services;
using GameLagDoctor.UI;

namespace GameLagDoctor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        AppLog.Current.Trim();
        AppLog.Current.Info($"start, version {typeof(AppLog).Assembly.GetName().Version}, {Environment.OSVersion.VersionString}, 64-bit process: {Environment.Is64BitProcess}");
        AppLog.Current.InstallUnhandledHandlers((report, error) => MessageBox.Show(
            Loc.Format(S.CrashBody, error.Message, report), S.CrashTitle, MessageBoxButtons.OK, MessageBoxIcon.Error));

        var services = AppServices.Current;

        // --restore-all puts back everything the journal holds and exits. The uninstaller runs it,
        // so removing the app never leaves a power plan, a priority or a paused service behind.
        if (args.Any(argument => argument.Equals("--restore-all", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                services.Performance.RestorePending();
                AppLog.Current.Info("restore-all: everything in the journal was put back");
            }
            catch (Exception error) { AppLog.Current.Error("restore-all failed", error); }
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

        if (args.Any(argument => argument.Equals(StartupRegistrationService.BackgroundArgument, StringComparison.OrdinalIgnoreCase)))
        {
            var background = new BackgroundContext();
            instance.ListenForShow(background.RequestWindow);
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
        instance.ListenForShow(() =>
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
}
