namespace GameLagDoctor.Models;

/// <summary>Everything the device report shows, read once and rendered from here.</summary>
public sealed class DeviceReport
{
    /// <summary>"Windows 11 Pro": the family from the build number, the edition from the registry.</summary>
    public string WindowsName { get; init; } = "Windows";

    /// <summary>"23H2", "24H2". Null when Windows records no release name for this build.</summary>
    public string? WindowsRelease { get; init; }

    /// <summary>"22631.4317": the build number and the revision of the last update on it.</summary>
    public string? WindowsBuild { get; init; }

    /// <summary>Null when WMI returned no row for that class, which is what hides the line.</summary>
    public MachineInfo? Machine { get; init; }
    public BoardInfo? Board { get; init; }
    public BiosInfo? Bios { get; init; }
    public ProcessorInfo? Processor { get; init; }

    public bool Is64BitProcess { get; init; }
    public bool Is64BitOperatingSystem { get; init; }

    public string CpuName { get; init; } = "";
    public int LogicalProcessors { get; init; }

    public double TotalRamGb { get; init; }
    public double AvailableRamGb { get; init; }
    public double TotalPageFileGb { get; init; }
    public double AvailablePageFileGb { get; init; }

    public IReadOnlyList<MemoryModuleInfo> MemoryModules { get; init; } = Array.Empty<MemoryModuleInfo>();
    public MemoryDetail MemoryDetail { get; init; } = MemoryDetail.NotRead;
    public IReadOnlyList<GraphicsAdapterInfo> GraphicsAdapters { get; init; } = Array.Empty<GraphicsAdapterInfo>();
    public IReadOnlyList<LocalDriveInfo> Drives { get; init; } = Array.Empty<LocalDriveInfo>();
    public StorageDetail StorageDetail { get; init; } = StorageDetail.NotRead;
    public IReadOnlyList<PhysicalDiskInfo> PhysicalDisks { get; init; } = Array.Empty<PhysicalDiskInfo>();
    public IReadOnlyList<NetworkAdapterInfo> NetworkAdapters { get; init; } = Array.Empty<NetworkAdapterInfo>();
}

public sealed record MachineInfo(string? Manufacturer, string? Model);

public sealed record BoardInfo(string? Manufacturer, string? Product);

public sealed record BiosInfo(string? Vendor, string? Version);

public sealed record ProcessorInfo(int? Cores, string? CurrentMhz, string? MaxMhz, string? L2Kb, string? L3Kb);

public sealed record MemoryModuleInfo(double CapacityGb, string? Manufacturer, string? ConfiguredSpeed, string? RatedSpeed);

public sealed record GraphicsAdapterInfo(string Name, string? DriverVersion);

public sealed record LocalDriveInfo(string Name, string? Format, double TotalGb, double FreeGb, double FreePercent, bool Ready, string? Error);

public sealed record PhysicalDiskInfo(string Model, string? InterfaceType, double SizeGb, string? Status);

/// <summary>Speed is null when Windows does not report a link speed.</summary>
public sealed record NetworkAdapterInfo(string Name, double? SpeedMbps);
