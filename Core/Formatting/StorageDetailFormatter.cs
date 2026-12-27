using System.Text;
using GameLagDoctor.Models;

namespace GameLagDoctor.Core.Formatting;

/// <summary>Renders the storage reading: device type, bus, health and the reliability counters.</summary>
public static class StorageDetailFormatter
{
    public static string Render(StorageDetail detail)
    {
        var sb = new StringBuilder();
        sb.AppendLine(S.StorageDetailTitle);
        sb.AppendLine(S.ReportTableHeader);
        if (!detail.Read)
        {
            sb.AppendLine(S.StorageDetailUnavailable);
            return sb.ToString();
        }

        foreach (var disk in detail.Disks)
        {
            sb.AppendLine(Loc.Format(S.StorageDetailDisk, disk.Name, disk.SizeGb, MediaLabel(disk.MediaName), BusLabel(disk.BusName), disk.HealthStatus));
            var counters = new List<string>();
            if (!string.IsNullOrWhiteSpace(disk.Wear)) counters.Add(Loc.Format(S.StorageDetailWear, disk.Wear));
            if (!string.IsNullOrWhiteSpace(disk.Temperature)) counters.Add(Loc.Format(S.StorageDetailTemperature, disk.Temperature));
            if (!string.IsNullOrWhiteSpace(disk.PowerOnHours)) counters.Add(Loc.Format(S.StorageDetailHours, disk.PowerOnHours));
            if (counters.Count > 0) sb.AppendLine(Loc.Format(S.ReportIndented, string.Join(" · ", counters)));
        }

        sb.AppendLine(S.StorageDetailDisclaimer);
        return sb.ToString();
    }

    private static string MediaLabel(string media) => media switch
    {
        "SSD" => S.StorageMediaSsd,
        "HDD" => S.StorageMediaHdd,
        "" => S.MemoryTypeUnknown,
        _ => media
    };

    private static string BusLabel(string bus) => string.IsNullOrEmpty(bus) ? S.MemoryTypeUnknown : bus;
}
