using GameLagDoctor.Services;
using GameLagDoctor.UI;

namespace GameLagDoctor;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var services = AppServices.Current;
        services.LoadPreferences();
        AppTheme.Load(services.Settings.Theme);
        ApplicationConfiguration.Initialize();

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
