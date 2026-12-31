using System.Text;
using GameLagDoctor.Models;

namespace GameLagDoctor.Core.Formatting;

/// <summary>Turns the device model into the report the user reads, in the language they chose.</summary>
public static class DeviceReportFormatter
{
    public static string Render(DeviceReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine(S.DeviceReportTitle);
        sb.AppendLine(S.ReportTableHeader);
        // The release name is only printed when Windows records one; the build number is always there.
        var build = report.WindowsBuild ?? S.ReportNotAvailable;
        sb.AppendLine(string.IsNullOrEmpty(report.WindowsRelease)
            ? Loc.Format(S.DeviceReportOsNoRelease, report.WindowsName, build)
            : Loc.Format(S.DeviceReportOs, report.WindowsName, report.WindowsRelease, build));

        if (report.Machine is { } machine)
            sb.AppendLine(Loc.Format(S.DeviceReportMachine, machine.Manufacturer ?? S.ReportNotAvailable, machine.Model ?? string.Empty));
        if (report.Board is { } board)
            sb.AppendLine(Loc.Format(S.DeviceReportBoard, board.Manufacturer ?? S.ReportNotAvailable, board.Product ?? string.Empty));
        if (report.Bios is { } bios)
            sb.AppendLine(Loc.Format(S.DeviceReportBios, bios.Vendor ?? S.ReportNotAvailable, bios.Version ?? string.Empty));

        sb.AppendLine(Loc.Format(S.DeviceReportArchitecture, Architecture(report.Is64BitProcess), Architecture(report.Is64BitOperatingSystem)));
        sb.AppendLine(Loc.Format(S.DeviceReportCpu, report.CpuName));
        object cores = report.Processor is { Cores: int physical } ? physical : S.ReportNotAvailable;
        sb.AppendLine(Loc.Format(S.DeviceReportCores, cores, report.LogicalProcessors));
        if (report.Processor is { } processor)
            sb.AppendLine(Loc.Format(S.DeviceReportClocks,
                processor.CurrentMhz ?? S.ReportNotAvailable,
                processor.MaxMhz ?? S.ReportNotAvailable,
                processor.L2Kb ?? "-",
                processor.L3Kb ?? "-"));

        sb.AppendLine(Loc.Format(S.DeviceReportMemory, report.TotalRamGb, report.AvailableRamGb));
        sb.AppendLine(Loc.Format(S.DeviceReportVirtualMemory, report.TotalPageFileGb, report.AvailablePageFileGb));

        sb.AppendLine();
        sb.AppendLine(S.DeviceReportRamModules);
        if (report.MemoryModules.Count == 0) sb.AppendLine(S.DeviceReportRamModulesUnavailable);
        foreach (var module in report.MemoryModules)
            sb.AppendLine(Loc.Format(S.DeviceReportRamModule, module.CapacityGb, module.Manufacturer ?? "-", module.ConfiguredSpeed ?? module.RatedSpeed ?? "-"));

        sb.AppendLine();
        sb.Append(MemoryDetailFormatter.Render(report.MemoryDetail));

        sb.AppendLine();
        sb.AppendLine(S.DeviceReportGraphics);
        sb.AppendLine(S.ReportTableHeader);
        if (report.GraphicsAdapters.Count == 0) sb.AppendLine(S.DeviceReportGraphicsUnavailable);
        foreach (var adapter in report.GraphicsAdapters)
        {
            sb.AppendLine(Loc.Format(S.ReportBulletGeneric, adapter.Name));
            sb.AppendLine(Loc.Format(S.DeviceReportDriverVersion, adapter.DriverVersion ?? S.ReportNotAvailable));
        }

        sb.AppendLine();
        sb.AppendLine(S.DeviceReportLocalDrives);
        sb.AppendLine(S.ReportTableHeader);
        foreach (var drive in report.Drives)
        {
            if (drive.Error is not null) { sb.AppendLine(Loc.Format(S.DeviceReportDriveError, drive.Name, drive.Error)); continue; }
            if (!drive.Ready) { sb.AppendLine(Loc.Format(S.DeviceReportDriveNotReady, drive.Name)); continue; }
            sb.AppendLine(Loc.Format(S.DeviceReportDrive, drive.Name, drive.Format ?? string.Empty, drive.TotalGb, drive.FreeGb, drive.FreePercent));
        }

        sb.AppendLine();
        sb.Append(StorageDetailFormatter.Render(report.StorageDetail));

        sb.AppendLine();
        sb.AppendLine(S.DeviceReportPhysicalDisks);
        foreach (var disk in report.PhysicalDisks)
            sb.AppendLine(Loc.Format(S.DeviceReportPhysicalDisk, disk.Model, disk.InterfaceType ?? "-", disk.SizeGb, disk.Status ?? S.ReportNotAvailable));

        sb.AppendLine();
        sb.AppendLine(S.DeviceReportAdapters);
        if (report.NetworkAdapters.Count == 0) sb.AppendLine(S.DeviceReportAdaptersUnavailable);
        foreach (var adapter in report.NetworkAdapters.Take(12))
            sb.AppendLine(Loc.Format(S.DeviceReportAdapter, adapter.Name,
                adapter.SpeedMbps is double speed ? Loc.Format(S.DeviceReportSpeedMbps, speed) : S.DeviceReportSpeedUnavailable));

        sb.AppendLine();
        sb.AppendLine(S.DeviceReportTemperatureNote);
        return sb.ToString();
    }

    private static string Architecture(bool is64Bit) => is64Bit ? S.Arch64Bit : S.Arch32Bit;
}
