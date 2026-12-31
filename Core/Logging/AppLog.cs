using System.Text;
using GameLagDoctor.Infrastructure;

namespace GameLagDoctor.Core;

/// <summary>
/// One log file per day in the user's own AppData folder, and a crash report beside it when
/// something throws all the way out. Logging never throws and never blocks the app: if the file
/// cannot be written, the app carries on without it.
/// </summary>
public sealed class AppLog
{
    /// <summary>
    /// The operating system as the kernel reports it, read once. It is in the crash report because a
    /// report that says "Windows 10" on a Windows 11 machine is the first thing a reader stops
    /// trusting, and it is the first thing this app got wrong.
    /// </summary>
    private static readonly Lazy<string> WindowsLine = new(() =>
    {
        try
        {
            var info = WindowsVersionInfo.Read(new RegistryStore());
            return info.LogLine + " | this process reports " + Environment.OSVersion.VersionString;
        }
        catch { return Environment.OSVersion.VersionString; }
    });

    private readonly object gate = new();
    private readonly string folder;
    private const int FilesToKeep = 7;
    private const int CrashReportsToKeep = 10;

    public static AppLog Current { get; } = new(AppPaths.LogsFolder);

    public AppLog(string folder) => this.folder = folder;

    public string CurrentFile
    {
        get
        {
            try { return Path.Combine(folder, $"gamelagdoctor-{DateTime.Now:yyyyMMdd}.log"); }
            catch { return string.Empty; }
        }
    }

    public void Info(string message) => Write("INFO", message, null);

    public void Warn(string message) => Write("WARN", message, null);

    public void Error(string message, Exception? error = null) => Write("ERROR", message, error);

    private void Write(string level, string message, Exception? error)
    {
        try
        {
            var line = new StringBuilder()
                .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
                .Append(' ').Append(level).Append(' ')
                .Append(message);
            if (error is not null)
                line.AppendLine().Append(error);
            line.AppendLine();
            lock (gate)
            {
                Directory.CreateDirectory(folder);
                File.AppendAllText(CurrentFile, line.ToString());
            }
        }
        catch { /* a log that cannot be written must never become a second failure */ }
    }

    /// <summary>
    /// Writes a crash report with everything needed to understand it later, and returns its path
    /// so the message on screen can tell him where it is.
    /// </summary>
    public string? WriteCrashReport(string source, Exception error)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            var report = new StringBuilder()
                .AppendLine("GameLagDoctor crash report")
                .AppendLine("When: " + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"))
                .AppendLine("Source: " + source)
                .AppendLine("Version: " + (typeof(AppLog).Assembly.GetName().Version?.ToString() ?? "unknown"))
                .AppendLine("Windows: " + WindowsLine.Value)
                .AppendLine("64-bit process: " + Environment.Is64BitProcess)
                .AppendLine("Framework: " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription)
                .AppendLine()
                .AppendLine("Exception:")
                .AppendLine(error.ToString())
                .AppendLine()
                .AppendLine("Recent log:")
                .AppendLine(ReadTail(80));
            File.WriteAllText(path, report.ToString());
            TrimCrashReports();
            return path;
        }
        catch { return null; }
    }

    /// <summary>The last few lines of today's log, for a crash report.</summary>
    private string ReadTail(int lines)
    {
        try
        {
            var file = CurrentFile;
            if (!File.Exists(file)) return "(no log yet)";
            var all = File.ReadAllLines(file);
            return string.Join(Environment.NewLine, all.Skip(Math.Max(0, all.Length - lines)));
        }
        catch { return "(log could not be read)"; }
    }

    /// <summary>
    /// Catches everything that escapes the UI thread and the app domain, records it, and tells
    /// him where the report is. It never pretends the failure did not happen.
    /// </summary>
    public void InstallUnhandledHandlers(Action<string, Exception>? tell = null)
    {
        Application.ThreadException += (_, e) => Handle("UI thread", e.Exception, tell);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error) Handle("app domain", error, tell);
            else Handle("app domain", new Exception(e.ExceptionObject?.ToString() ?? "unknown failure"), tell);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Handle("background task", e.Exception, tell);
            e.SetObserved();
        };
    }

    private void Handle(string source, Exception error, Action<string, Exception>? tell)
    {
        Error($"unhandled failure on the {source}", error);
        var path = WriteCrashReport(source, error);
        try { tell?.Invoke(path ?? "(report could not be written)", error); } catch { }
    }

    /// <summary>Keeps the newest crash reports and deletes the rest, so a crash loop cannot fill the disk.</summary>
    private void TrimCrashReports()
    {
        try
        {
            var old = Directory.GetFiles(folder, "crash-*.txt")
                .OrderByDescending(path => path, StringComparer.Ordinal)
                .Skip(CrashReportsToKeep);
            foreach (var path in old) { try { File.Delete(path); } catch { } }
        }
        catch { }
    }

    /// <summary>Keeps the log folder small: today plus a week of history.</summary>
    public void Trim()
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            var old = Directory.GetFiles(folder, "gamelagdoctor-*.log")
                .OrderByDescending(path => path, StringComparer.Ordinal)
                .Skip(FilesToKeep);
            foreach (var path in old) { try { File.Delete(path); } catch { } }
        }
        catch { }
    }
}
