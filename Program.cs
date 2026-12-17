namespace GameLagDoctor;
internal static class Program
{
 [STAThread] private static void Main(){AppLanguage.Load();AppTheme.Load();ApplicationConfiguration.Initialize();Application.Run(new MainForm());}
}
