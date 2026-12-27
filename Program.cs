using GameLagDoctor.Core;
using GameLagDoctor.Services;
using GameLagDoctor.UI;

namespace GameLagDoctor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var services = AppServices.Current;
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
            Application.Run(background);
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
    }
}
