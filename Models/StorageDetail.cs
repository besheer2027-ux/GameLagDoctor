namespace GameLagDoctor.Models;

/// <summary>The storage reading: device type, bus and the reliability counters behind the health line.</summary>
public sealed class StorageDetail
{
    public static readonly StorageDetail NotRead = new() { Read = false };

    public bool Read { get; init; }
    public IReadOnlyList<StorageDeviceDetail> Disks { get; init; } = Array.Empty<StorageDeviceDetail>();
}

public sealed record StorageDeviceDetail(
    string Name,
    double SizeGb,
    string MediaName,
    string BusName,
    string HealthStatus,
    string? Wear,
    string? Temperature,
    string? PowerOnHours);
