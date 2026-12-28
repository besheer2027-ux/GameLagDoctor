using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// The three Windows scans. They collect findings and detail sections as data; the formatter
/// turns that into text, so the same scan reads correctly in either language.
/// </summary>
public sealed class DiagnosticsService
{
    private readonly IWmiClient wmi;
    private readonly IPowerShellRunner powerShell;
    private readonly IProcessRunner runner;
    private readonly ProcessCatalogService processCatalog;
    private readonly SystemMetricsService metrics;

    public DiagnosticsService(IWmiClient wmi, IPowerShellRunner powerShell, IProcessRunner runner, ProcessCatalogService processCatalog, SystemMetricsService metrics)
    {
        this.wmi = wmi;
        this.powerShell = powerShell;
        this.runner = runner;
        this.processCatalog = processCatalog;
        this.metrics = metrics;
    }

    public ScanReport ScanQuick(IProgress<string>? progress = null)
    {
        var report = new ScanReport();

        progress?.Report(Core.S.ReadingMemory);
        var memory = metrics.ReadMemory();
        var ramGb = memory.TotalPhys / 1073741824.0;
        var ramUsedGb = (memory.TotalPhys - memory.AvailPhys) / 1073741824.0;
        var ramFreeGb = memory.AvailPhys / 1073741824.0;
        var ramPercent = memory.TotalPhys > 0 ? 100.0 * ramUsedGb / ramGb : 0;

        var memorySection = new ScanSection(nameof(Core.S.Memory3));
        memorySection.Lines.Add(ReportLine.Bullet(nameof(Core.S.X000GBInstalled1), ramGb, ramUsedGb, ramPercent, ramFreeGb));
        report.Sections.Add(memorySection);

        if (ramPercent >= 90)
            report.Critical.Add(new Finding(nameof(Core.S.MemoryIs00FullRight), ramPercent, ramFreeGb));
        else if (ramPercent >= 75 || (ramGb <= 8.5 && ramPercent >= 60))
            report.Warnings.Add(new Finding(nameof(Core.S.MemoryIsAt00The), ramPercent, ramGb));
        else
            report.Good.Add(new Finding(nameof(Core.S.Memory000GB1), ramGb, ramPercent));

        progress?.Report(Core.S.CheckingDrives);
        var storageSection = new ScanSection(nameof(Core.S.Storage));
        report.Sections.Add(storageSection);
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(item => item.DriveType == DriveType.Fixed && item.IsReady))
            {
                var totalGb = drive.TotalSize / 1073741824.0;
                var freeGb = drive.AvailableFreeSpace / 1073741824.0;
                var percent = totalGb > 0 ? 100.0 * freeGb / totalGb : 0;
                storageSection.Lines.Add(ReportLine.Bullet(nameof(Core.S.DriveSpaceLine), drive.Name, totalGb, freeGb, percent));
                if (percent < 5 || freeGb < 10)
                    report.Critical.Add(new Finding(nameof(Core.S.DriveHas100GB), drive.Name, freeGb, percent));
                else if (percent < 12)
                    report.Warnings.Add(new Finding(nameof(Core.S.DriveIs100Free), drive.Name, percent));
                else
                    report.Good.Add(new Finding(nameof(Core.S.Has10GBFree), drive.Name, freeGb));
            }
        }
        catch (Exception ex) { storageSection.Lines.Add(ReportLine.Text(ex.Message, ReportLineStyle.Bullet)); }

        progress?.Report(Core.S.CheckingRunningApps);
        var appsSection = new ScanSection(nameof(Core.S.HeaviestRunningApps));
        report.Sections.Add(appsSection);
        try
        {
            var running = processCatalog.GetRunningUserProcesses();
            foreach (var item in running.Take(5)) appsSection.Lines.Add(ReportLine.Bullet(nameof(Core.S.ProcessMemoryLine), item.Name, item.MemoryMb));
            var heavy = running.FirstOrDefault(item => item.MemoryMb >= 1200);
            if (heavy is not null) report.Warnings.Add(new Finding(nameof(Core.S.IsHolding10MBOf), heavy.Name, heavy.MemoryMb));
            else report.Good.Add(new Finding(nameof(Core.S.NoSingleAppIsHoggingMemory)));
        }
        catch { appsSection.Lines.Add(ReportLine.Bullet(nameof(Core.S.CouldNotReadRunningApps))); }

        progress?.Report(Core.S.CheckingDeviceStatus);
        var devicesSection = new ScanSection(nameof(Core.S.Devices));
        report.Sections.Add(devicesSection);
        try
        {
            var devices = wmi.Query("SELECT Name,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0", "Name", "ConfigManagerErrorCode");
            var broken = devices.Where(device => device.GetValueOrDefault("ConfigManagerErrorCode", "0") != "22").ToList();
            foreach (var device in devices.Take(10))
            {
                var code = device.GetValueOrDefault("ConfigManagerErrorCode", "?");
                var name = device.GetValueOrDefault("Name", Core.S.UnknownDevice);
                var meaning = code == "22" ? Core.S.DisabledUsuallyOnPurpose : Core.Loc.Format(Core.S.DriverOrHardwareProblemCode, code);
                devicesSection.Lines.Add(ReportLine.Bullet(nameof(Core.S.ReportPair), name, meaning));
            }
            if (devices.Count == 0)
            {
                devicesSection.Lines.Add(ReportLine.Bullet(nameof(Core.S.NoDeviceProblemCodesReported)));
                report.Good.Add(new Finding(nameof(Core.S.NoDeviceProblems)));
            }
            else if (broken.Count > 0)
            {
                report.Warnings.Add(new Finding(nameof(Core.S.DeviceSShowADriverOr), broken.Count));
            }
        }
        catch { devicesSection.Lines.Add(ReportLine.Bullet(nameof(Core.S.CouldNotReadDeviceStatus))); }

        progress?.Report(Core.S.ReviewingStartupApps);
        var startupSection = new ScanSection(nameof(Core.S.StartupApps));
        report.Sections.Add(startupSection);
        try
        {
            var startup = wmi.Query("SELECT Name,Command,Location FROM Win32_StartupCommand", "Name", "Command", "Location");
            startupSection.Lines.Add(ReportLine.Bullet(nameof(Core.S.Entries), startup.Count));
            foreach (var item in startup.Take(12)) startupSection.Lines.Add(ReportLine.Text(item.GetValueOrDefault("Name", "?"), ReportLineStyle.SubBullet));
            if (startup.Count > 20) report.Warnings.Add(new Finding(nameof(Core.S.AppsStartWithWindowsTurningOff), startup.Count));
            else report.Good.Add(new Finding(nameof(Core.S.StartupApps2), startup.Count));
        }
        catch { startupSection.Lines.Add(ReportLine.Bullet(nameof(Core.S.CouldNotReadTheStartupList))); }

        report.Notes.Add(new Finding(nameof(Core.S.WindowsFileChecksSFCAndDISM)));
        return report;
    }

    /// <summary>
    /// The Windows file check. SFC always runs; DISM only when it is asked for, because it can take
    /// twenty minutes on its own. Both can be stopped: cancelling kills the tool and says so.
    /// </summary>
    public ScanReport ScanWindowsFileCheck(IProgress<string>? progress = null, bool includeDism = false, CancellationToken token = default)
    {
        var report = new ScanReport();
        var section = new ScanSection(nameof(Core.S.WindowsFileChecks));
        report.Sections.Add(section);

        var checks = new List<(string Name, string File, string Args, int Timeout)>
        {
            ("SFC /verifyonly", "sfc.exe", "/verifyonly", 900000)
        };
        if (includeDism) checks.Add(("DISM /ScanHealth", "dism.exe", "/Online /Cleanup-Image /ScanHealth", 1200000));

        foreach (var check in checks)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(check.File == "sfc.exe" ? Core.S.VerifyingWindowsSystemFiles : Core.S.ScanningTheWindowsImage);
            try
            {
                var result = runner.Capture(check.File, check.Args, check.Timeout, token);
                var verdict = result.ExitCode == 0 ? Core.S.NoProblemsReported : Core.Loc.Format(Core.S.ReportedAProblemCode, result.ExitCode);
                section.Lines.Add(ReportLine.FromKey(nameof(Core.S.ReportCheckLine), result.ExitCode == 0 ? "✓" : "⚠", check.Name, verdict));
                var text = result.Output.Trim();
                if (text.Length > 0) section.Lines.Add(ReportLine.Text(text.Length > 4000 ? text[..4000] + Environment.NewLine + Core.S.OutputShortened : text));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                section.Lines.Add(ReportLine.FromKey(nameof(Core.S.ReportCheckLine), "⚠", check.Name, ex.Message));
            }
        }

        report.Notes.Add(new Finding(nameof(Core.S.MalwareScanningRunsThroughMicrosoftDefender)));
        return report;
    }

    public ScanReport ScanSecurity(IProgress<string>? progress = null)
    {
        var report = new ScanReport();

        progress?.Report(Core.S.CheckingMicrosoftDefender);
        var defender = new ScanSection(nameof(Core.S.MicrosoftDefender));
        report.Sections.Add(defender);
        try
        {
            var script = "try { $s=Get-MpComputerStatus; Write-Output ('AM=' + $s.AntivirusEnabled + ';RT=' + $s.RealTimeProtectionEnabled + ';Age=' + $s.AntivirusSignatureAge) } catch { Write-Output 'UNAVAILABLE' }";
            var result = powerShell.Run(script, 30000);
            if (result.Output.Contains("UNAVAILABLE") || !result.Output.Contains("AM="))
            {
                defender.Lines.Add(ReportLine.Bullet(nameof(Core.S.DefenderStatusCouldNotBeRead)));
            }
            else
            {
                var antivirus = ExtractToken(result.Output, "AM=").Equals("True", StringComparison.OrdinalIgnoreCase);
                var realtime = ExtractToken(result.Output, "RT=").Equals("True", StringComparison.OrdinalIgnoreCase);
                var age = int.TryParse(ExtractToken(result.Output, "Age="), out var days) ? days : -1;
                defender.Lines.Add(ReportLine.Bullet(nameof(Core.S.AntivirusRealTimeProtectionSignaturesDay),
                    antivirus ? Core.S.On : Core.S.Off,
                    realtime ? Core.S.On : Core.S.Off,
                    age));

                if (!antivirus) report.Critical.Add(new Finding(nameof(Core.S.MicrosoftDefenderAntivirusIsOffTurn)));
                else if (!realtime) report.Warnings.Add(new Finding(nameof(Core.S.RealTimeProtectionIsOffSo)));
                else if (age > 3) report.Warnings.Add(new Finding(nameof(Core.S.DefenderSignaturesAreDaysOldOpen), age));
                else report.Good.Add(new Finding(nameof(Core.S.DefenderIsOnWithCurrentSignatures)));
            }
        }
        catch (Exception ex) { defender.Lines.Add(ReportLine.Text(ex.Message, ReportLineStyle.Bullet)); }

        progress?.Report(Core.S.CheckingTheFirewall);
        var firewall = new ScanSection(nameof(Core.S.WindowsFirewall));
        report.Sections.Add(firewall);
        try
        {
            var script = "try { Get-NetFirewallProfile | ForEach-Object { Write-Output ($_.Name + '=' + $_.Enabled) } } catch { Write-Output 'UNAVAILABLE' }";
            var result = powerShell.Run(script, 30000);
            var off = 0;
            var seen = 0;
            foreach (var line in result.Output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.Contains('=')) continue;
                seen++;
                if (!trimmed.EndsWith("False", StringComparison.OrdinalIgnoreCase)) continue;
                off++;
                firewall.Lines.Add(ReportLine.Text(trimmed, ReportLineStyle.Bullet));
            }
            if (seen == 0) firewall.Lines.Add(ReportLine.Bullet(nameof(Core.S.FirewallStateCouldNotBeRead)));
            else if (off > 0) report.Critical.Add(new Finding(nameof(Core.S.FirewallProfileSAreTurnedOff), off));
            else report.Good.Add(new Finding(nameof(Core.S.FirewallIsOnForEveryProfile)));
        }
        catch (Exception ex) { firewall.Lines.Add(ReportLine.Text(ex.Message, ReportLineStyle.Bullet)); }

        progress?.Report(Core.S.CheckingWindowsUpdate);
        var update = new ScanSection(nameof(Core.S.WindowsUpdate));
        report.Sections.Add(update);
        try
        {
            var service = wmi.Query("SELECT State,StartMode FROM Win32_Service WHERE Name='wuauserv'", "State", "StartMode").FirstOrDefault();
            if (service is null)
            {
                update.Lines.Add(ReportLine.Bullet(nameof(Core.S.TheWindowsUpdateServiceWasNot)));
            }
            else
            {
                var state = service.GetValueOrDefault("State", "?");
                var mode = service.GetValueOrDefault("StartMode", "?");
                update.Lines.Add(ReportLine.Text($"{state} · {mode}", ReportLineStyle.Bullet));
                if (mode.Equals("Disabled", StringComparison.OrdinalIgnoreCase)) report.Warnings.Add(new Finding(nameof(Core.S.TheWindowsUpdateServiceIsDisabled)));
                else if (state.Equals("Stopped", StringComparison.OrdinalIgnoreCase)) report.Warnings.Add(new Finding(nameof(Core.S.TheWindowsUpdateServiceIsStopped)));
                else report.Good.Add(new Finding(nameof(Core.S.WindowsUpdateServiceIsRunning)));
            }
        }
        catch { update.Lines.Add(ReportLine.Bullet(nameof(Core.S.CouldNotReadTheUpdateService))); }

        progress?.Report(Core.S.ReadingRecentSystemErrors);
        var events = new ScanSection(nameof(Core.S.RecentSystemErrorsLast7Days));
        report.Sections.Add(events);
        try
        {
            var query = "*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 604800000]]]";
            var result = runner.Capture("wevtutil.exe", "qe System /q:\"" + query + "\" /c:12 /rd:true /f:text", 25000);
            var count = 0;
            var index = 0;
            while ((index = result.Output.IndexOf("Event[", index, StringComparison.Ordinal)) >= 0) { count++; index += 6; }
            // "Event[" is printed in the system language, so a count of zero with output present
            // means the log was not understood, not that the machine is clean.
            if (count == 0 && !string.IsNullOrWhiteSpace(result.Output) && result.ExitCode == 0)
            {
                events.Lines.Add(ReportLine.Bullet(nameof(Core.S.CouldNotReadTheSystemLog)));
                report.Warnings.Add(new Finding(nameof(Core.S.CouldNotReadTheSystemLog)));
                throw new InvalidOperationException("the event log output could not be counted");
            }
            // wevtutil is asked for at most 12 events, so 12 means "at least 12", not "12".
            var capped = count >= 12;
            events.Lines.Add(ReportLine.Bullet(nameof(Core.S.EventS), capped ? count + "+" : count.ToString()));
            if (count > 0) report.Warnings.Add(capped
                ? new Finding(nameof(Core.S.CriticalOrErrorEventsAtLeast), count)
                : new Finding(nameof(Core.S.CriticalOrErrorEventsInThe), count));
            else report.Good.Add(new Finding(nameof(Core.S.NoCriticalSystemErrorsThisWeek)));
        }
        catch { events.Lines.Add(ReportLine.Bullet(nameof(Core.S.CouldNotReadTheSystemLog))); }

        progress?.Report(Core.S.CheckingNetworkAdapters);
        var network = new ScanSection(nameof(Core.S.Network));
        report.Sections.Add(network);
        try
        {
            var adapters = wmi.Query("SELECT Description,NetConnectionStatus FROM Win32_NetworkAdapter WHERE NetEnabled=TRUE", "Description", "NetConnectionStatus");
            var connected = adapters.Count(item => item.GetValueOrDefault("NetConnectionStatus", "0") == "2");
            network.Lines.Add(ReportLine.Bullet(nameof(Core.S.AdapterSEnabledConnected), adapters.Count, connected));
            if (adapters.Count > 0 && connected == 0) report.Warnings.Add(new Finding(nameof(Core.S.NoNetworkAdapterIsConnectedRight)));
            else report.Good.Add(new Finding(nameof(Core.S.ANetworkAdapterIsConnected)));
        }
        catch { network.Lines.Add(ReportLine.Bullet(nameof(Core.S.CouldNotReadNetworkAdapters))); }

        return report;
    }

    private static string ExtractToken(string text, string key)
    {
        var start = text.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return string.Empty;
        start += key.Length;
        var end = start;
        while (end < text.Length && char.IsLetterOrDigit(text[end])) end++;
        return text[start..end];
    }
}
