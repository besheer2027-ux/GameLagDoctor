using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// The deeper hardware reading: RAM module identity from SPD, and storage type, bus and health.
/// Both come from CIM through PowerShell, which is the only interface Windows offers for them.
/// </summary>
public sealed class HardwareDetailsService
{
    private static readonly Dictionary<string, string> KnownBrands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["samsung"] = "M", ["kingston"] = "K", ["crucial"] = "CT", ["micron"] = "MT",
        ["hynix"] = "H", ["sk hynix"] = "H", ["corsair"] = "CM", ["adata"] = "AD",
        ["g.skill"] = "F", ["gskill"] = "F", ["team"] = "T", ["teamgroup"] = "T",
        ["patriot"] = "P", ["pny"] = "P", ["apacer"] = "A", ["transcend"] = "T",
        ["silicon power"] = "S", ["lexar"] = "L", ["netac"] = "N", ["klevv"] = "K",
        ["hyperx"] = "K", ["kingmax"] = "K", ["geil"] = "G", ["v-color"] = "V", ["vcolor"] = "V"
    };

    private readonly IPowerShellRunner powerShell;
    public HardwareDetailsService(IPowerShellRunner powerShell) => this.powerShell = powerShell;

    public MemoryDetail ReadMemoryDetail()
    {
        var modules = powerShell.RunJson("Get-CimInstance Win32_PhysicalMemory | Select-Object Manufacturer,PartNumber,Capacity,Speed,ConfiguredClockSpeed,SMBIOSMemoryType,FormFactor,DeviceLocator,BankLabel | ConvertTo-Json -Compress", 25000);
        if (modules.Count == 0) return MemoryDetail.NotRead;

        var details = new List<MemoryModuleDetail>();
        var flags = new List<MemoryFlag>();
        var brands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var module in modules)
        {
            var manufacturer = module.GetValueOrDefault("Manufacturer", "").Trim();
            var part = module.GetValueOrDefault("PartNumber", "").Trim();
            var capacity = double.TryParse(module.GetValueOrDefault("Capacity", "0"), out var bytes) ? bytes / 1073741824.0 : 0;
            var rated = module.GetValueOrDefault("Speed", "-");
            var running = module.GetValueOrDefault("ConfiguredClockSpeed", "-");
            var typeCode = int.TryParse(module.GetValueOrDefault("SMBIOSMemoryType", "0"), out var type) ? type : 0;
            var formCode = int.TryParse(module.GetValueOrDefault("FormFactor", "0"), out var form) ? form : 0;
            var slot = module.GetValueOrDefault("DeviceLocator", module.GetValueOrDefault("BankLabel", Core.S.MemorySlotUnknown));

            details.Add(new MemoryModuleDetail(slot, capacity, MemoryTypeName(typeCode), MemoryTypeCode(typeCode), FormFactorName(formCode), FormFactorCode(formCode), manufacturer, part, rated, running));

            if (!string.IsNullOrWhiteSpace(manufacturer)) brands.Add(manufacturer);
            if (!string.IsNullOrWhiteSpace(part)) parts.Add(part);

            if (string.IsNullOrWhiteSpace(manufacturer)
                || manufacturer.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
                || manufacturer.All(character => character == '0')
                || manufacturer.Equals("Not Specified", StringComparison.OrdinalIgnoreCase))
                flags.Add(new MemoryFlag(MemoryFlagKind.NoBrand, slot));

            if (string.IsNullOrWhiteSpace(part) || part.All(character => character == '0') || part.Equals("Undefined", StringComparison.OrdinalIgnoreCase))
                flags.Add(new MemoryFlag(MemoryFlagKind.NoPartNumber, slot));

            if (manufacturer.Length > 0 && KnownBrands.TryGetValue(manufacturer, out var prefix) && part.Length > 0 && !part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                flags.Add(new MemoryFlag(MemoryFlagKind.UnexpectedPartPattern, slot, part, manufacturer));

            if (int.TryParse(rated, out var ratedSpeed) && int.TryParse(running, out var runningSpeed) && ratedSpeed > 0 && runningSpeed > 0 && runningSpeed < ratedSpeed * 0.7)
                flags.Add(new MemoryFlag(MemoryFlagKind.RunningBelowRated, slot, null, null, runningSpeed, ratedSpeed));
        }

        return new MemoryDetail
        {
            Read = true,
            Modules = details,
            Flags = flags,
            Brands = brands.ToList(),
            SameModelAcrossModules = parts.Count == 1,
            ModuleCount = modules.Count
        };
    }

    public StorageDetail ReadStorageDetail()
    {
        var disks = powerShell.RunJson("Get-PhysicalDisk | Select-Object FriendlyName,MediaType,BusType,Size,HealthStatus,OperationalStatus | ConvertTo-Json -Compress", 25000);
        var counters = powerShell.RunJson("Get-PhysicalDisk | ForEach-Object { $c = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue; [pscustomobject]@{ FriendlyName = $_.FriendlyName; Wear = $c.Wear; Temperature = $c.Temperature; Hours = $c.PowerOnHours } } | ConvertTo-Json -Compress", 25000);
        if (disks.Count == 0) return StorageDetail.NotRead;

        var details = new List<StorageDeviceDetail>();
        foreach (var disk in disks)
        {
            var name = disk.GetValueOrDefault("FriendlyName", Core.S.ReportUnknown);
            var size = double.TryParse(disk.GetValueOrDefault("Size", "0"), out var bytes) ? bytes / 1073741824.0 : 0;
            var media = MediaName(disk.GetValueOrDefault("MediaType", ""));
            var bus = BusName(int.TryParse(disk.GetValueOrDefault("BusType", "0"), out var busCode) ? busCode : 0);
            var health = disk.GetValueOrDefault("HealthStatus", Core.S.ReportNotAvailable);

            var counter = counters.FirstOrDefault(item => string.Equals(item.GetValueOrDefault("FriendlyName", ""), name, StringComparison.OrdinalIgnoreCase));
            details.Add(new StorageDeviceDetail(
                name,
                size,
                media,
                bus,
                health,
                counter?.GetValueOrDefault("Wear", ""),
                counter?.GetValueOrDefault("Temperature", ""),
                counter?.GetValueOrDefault("Hours", "")));
        }

        return new StorageDetail { Read = true, Disks = details };
    }

    /// <summary>Industry names stay as they are; only the "unknown" cases are translated.</summary>
    private static string MemoryTypeName(int code) => code switch
    {
        20 => "DDR", 21 => "DDR2", 22 => "DDR2 FB-DIMM", 24 => "DDR3", 26 => "DDR4",
        27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5",
        35 => "LPDDR5", 36 => "HBM", 37 => "HBM2",
        _ => string.Empty
    };

    private static int MemoryTypeCode(int code) => MemoryTypeName(code).Length > 0 || code == 0 ? 0 : code;

    private static string FormFactorName(int code) => code switch
    {
        8 => "DIMM", 12 => "SODIMM", 13 => "SRIMM",
        _ => string.Empty
    };

    private static int FormFactorCode(int code) => FormFactorName(code).Length > 0 || code == 0 ? 0 : code;

    private static string MediaName(string media) => media switch
    {
        "SSD" => "SSD",
        "HDD" => "HDD",
        "SCM" => "SCM",
        _ => string.Empty
    };

    private static string BusName(int code) => code switch
    {
        3 => "ATA", 7 => "USB", 8 => "RAID", 10 => "SAS", 11 => "SATA", 12 => "SD",
        13 => "MMC", 14 => "Virtual", 15 => "File-backed", 16 => "Storage Spaces",
        17 => "NVMe", 18 => "SCM", 19 => "UFS",
        _ => string.Empty
    };
}
