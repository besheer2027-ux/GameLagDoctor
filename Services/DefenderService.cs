using GameLagDoctor.Infrastructure;

namespace GameLagDoctor.Services;

/// <summary>Starts a Microsoft Defender scan with the engine already installed in Windows.</summary>
public sealed class DefenderService
{
    private readonly IProcessRunner runner;
    public DefenderService(IProcessRunner runner) => this.runner = runner;

    public void StartScan(bool full)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender", "Platform");
        var executable = Directory.Exists(root)
            ? Directory.GetDirectories(root).OrderByDescending(Directory.GetLastWriteTimeUtc).Select(directory => Path.Combine(directory, "MpCmdRun.exe")).FirstOrDefault(File.Exists)
            : null;
        executable ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        if (!File.Exists(executable)) throw new FileNotFoundException(Core.S.ErrorDefenderNotFound);
        runner.StartVisible(executable, $"-Scan -ScanType {(full ? 2 : 1)}", Path.GetDirectoryName(executable));
    }
}
