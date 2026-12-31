using System.Globalization;
using System.Text.RegularExpressions;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;
using Microsoft.Win32;

namespace GameLagDoctor.Services;

/// <summary>Reads what the machine is: the device report, and the overclocking compatibility check.</summary>
public sealed class HardwareInfoService
{
    private const string GpuClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    private const string CpuKey = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";

    private readonly IWmiClient wmi;
    private readonly IRegistryStore registry;
    private readonly HardwareDetailsService details;
    private readonly SystemMetricsService metrics;

    public HardwareInfoService(IWmiClient wmi, IRegistryStore registry, HardwareDetailsService details, SystemMetricsService metrics)
    {
        this.wmi = wmi;
        this.registry = registry;
        this.details = details;
        this.metrics = metrics;
    }

    public DeviceReport ReadDeviceReport()
    {
        var memory = metrics.ReadMemory();
        var computer = wmi.Query("SELECT Manufacturer,Model FROM Win32_ComputerSystem", "Manufacturer", "Model").FirstOrDefault();
        // Every socket, not the first row. Win32_Processor returns one row per processor package, and
        // reading only the first one reported half the cores of a two-socket machine as the whole.
        var processors = wmi.Query(
            "SELECT Name,NumberOfCores,NumberOfLogicalProcessors,CurrentClockSpeed,MaxClockSpeed,L2CacheSize,L3CacheSize FROM Win32_Processor",
            "Name", "NumberOfCores", "NumberOfLogicalProcessors", "CurrentClockSpeed", "MaxClockSpeed", "L2CacheSize", "L3CacheSize");
        var cpu = processors.FirstOrDefault();
        var board = wmi.Query("SELECT Manufacturer,Product,Version FROM Win32_BaseBoard", "Manufacturer", "Product", "Version").FirstOrDefault();
        var bios = wmi.Query("SELECT Manufacturer,SMBIOSBIOSVersion,ReleaseDate FROM Win32_BIOS", "Manufacturer", "SMBIOSBIOSVersion", "ReleaseDate").FirstOrDefault();
        var memoryModules = wmi.Query("SELECT Capacity,Speed,ConfiguredClockSpeed,Manufacturer,PartNumber FROM Win32_PhysicalMemory", "Capacity", "Speed", "ConfiguredClockSpeed", "Manufacturer", "PartNumber");
        var physicalDisks = wmi.Query("SELECT Model,InterfaceType,MediaType,Size,Status FROM Win32_DiskDrive", "Model", "InterfaceType", "MediaType", "Size", "Status");
        var adapters = wmi.Query("SELECT Name,NetEnabled,Speed,MACAddress,Manufacturer FROM Win32_NetworkAdapter WHERE NetEnabled = TRUE", "Name", "NetEnabled", "Speed", "MACAddress", "Manufacturer");
        // The operating system is read once, by the only code that knows Windows 11 is a build number
        // and not the string in ProductName.
        var windows = WindowsVersionInfo.Read(registry);

        return new DeviceReport
        {
            WindowsName = windows.DisplayName,
            WindowsRelease = windows.Release,
            WindowsBuild = windows.BuildText,
            Machine = computer is null ? null : new MachineInfo(computer.GetValueOrDefault("Manufacturer"), computer.GetValueOrDefault("Model")),
            Board = board is null ? null : new BoardInfo(board.GetValueOrDefault("Manufacturer"), board.GetValueOrDefault("Product")),
            Bios = bios is null ? null : new BiosInfo(bios.GetValueOrDefault("Manufacturer"), bios.GetValueOrDefault("SMBIOSBIOSVersion")),
            Processor = cpu is null ? null : new ProcessorInfo(
                CountAcross(processors, "NumberOfCores"),
                cpu.GetValueOrDefault("CurrentClockSpeed"),
                cpu.GetValueOrDefault("MaxClockSpeed"),
                TotalText(processors, "L2CacheSize"),
                TotalText(processors, "L3CacheSize")),
            Is64BitProcess = Environment.Is64BitProcess,
            Is64BitOperatingSystem = Environment.Is64BitOperatingSystem,
            CpuName = ReadCpuName(cpu?.GetValueOrDefault("Name")),
            // What Windows says the machine has, not what this process is allowed to use: the two
            // differ on a machine with more than 64 logical processors.
            LogicalProcessors = CountAcross(processors, "NumberOfLogicalProcessors") ?? ProcessorTopology.ActiveLogicalProcessors,
            TotalRamGb = memory.TotalPhys / 1073741824.0,
            AvailableRamGb = memory.AvailPhys / 1073741824.0,
            TotalPageFileGb = memory.TotalPageFile / 1073741824.0,
            AvailablePageFileGb = memory.AvailPageFile / 1073741824.0,
            MemoryModules = memoryModules.Select(module => new MemoryModuleInfo(
                ulong.TryParse(module.GetValueOrDefault("Capacity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes) ? bytes / 1073741824.0 : 0,
                module.GetValueOrDefault("Manufacturer", "-"),
                module.GetValueOrDefault("ConfiguredClockSpeed", module.GetValueOrDefault("Speed", "-")),
                module.GetValueOrDefault("Speed", "-"))).ToList(),
            MemoryDetail = details.ReadMemoryDetail(),
            GraphicsAdapters = ReadGraphicsAdapters(),
            Drives = ReadDrives(),
            StorageDetail = details.ReadStorageDetail(),
            PhysicalDisks = physicalDisks.Select(disk => new PhysicalDiskInfo(
                disk.GetValueOrDefault("Model", Core.S.ReportUnknown),
                disk.GetValueOrDefault("InterfaceType", "-"),
                ulong.TryParse(disk.GetValueOrDefault("Size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes) ? bytes / 1073741824.0 : 0,
                disk.GetValueOrDefault("Status", Core.S.ReportNotAvailable))).ToList(),
            NetworkAdapters = adapters.Select(adapter => new NetworkAdapterInfo(
                adapter.GetValueOrDefault("Name", Core.S.ReportUnknown),
                ulong.TryParse(adapter.GetValueOrDefault("Speed"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bitsPerSecond) ? bitsPerSecond / 1000000.0 : null)).ToList()
        };
    }

    public TuningCompatibilityReport ReadTuningCompatibility()
    {
        var cpuName = ReadCpuName();
        var system = wmi.Query("SELECT Manufacturer,Model FROM Win32_ComputerSystem", "Manufacturer", "Model").FirstOrDefault();
        var bios = wmi.Query("SELECT Manufacturer,SMBIOSBIOSVersion FROM Win32_BIOS", "Manufacturer", "SMBIOSBIOSVersion").FirstOrDefault();
        var adapters = ReadGraphicsAdapters().Select(adapter => adapter.Name).ToList();

        return new TuningCompatibilityReport
        {
            CpuName = cpuName,
            SystemManufacturer = system?.GetValueOrDefault("Manufacturer"),
            SystemModel = system?.GetValueOrDefault("Model"),
            BiosVendor = bios?.GetValueOrDefault("Manufacturer"),
            BiosVersion = bios?.GetValueOrDefault("SMBIOSBIOSVersion"),
            GraphicsAdapters = adapters,
            CpuVerdict = CpuVerdictFor(cpuName),
            GpuVerdicts = adapters.Select(name => new GpuTuningResult(name, GpuVerdictFor(name))).ToList()
        };
    }

    /// <summary>Intel documents XTU multiplier overclocking only for K/KF/HK/X/XE parts.</summary>
    private static CpuTuningVerdict CpuVerdictFor(string cpuName)
    {
        if (cpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase))
        {
            var model = Regex.Match(cpuName, @"\bi[3579]-\d{4,5}[A-Z]{0,3}\b", RegexOptions.IgnoreCase).Value;
            var suffix = Regex.Match(model, @"[A-Z]+$", RegexOptions.IgnoreCase).Value;
            return suffix is "K" or "KF" or "HK" or "X" or "XE"
                ? CpuTuningVerdict.IntelXtuWithoutAdapter
                : CpuTuningVerdict.LockedIntelModel;
        }
        if (cpuName.Contains("AMD", StringComparison.OrdinalIgnoreCase)) return CpuTuningVerdict.AmdWithoutVerifiedInterface;
        return CpuTuningVerdict.NoVerifiedInterface;
    }

    private static GpuTuningVerdict GpuVerdictFor(string name)
    {
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return GpuTuningVerdict.NoVerifiedClockPath;
        if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return GpuTuningVerdict.AmdSupportNotVerified;
        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return GpuTuningVerdict.NoVerifiedIntelAdapter;
        return GpuTuningVerdict.NoVerifiedVendorAdapter;
    }

    /// <summary>The processor's own name string: the registry first, then WMI when that key is unreadable.</summary>
    private string ReadCpuName(string? fromWmi = null)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            var name = registry.ReadString(RegistryHive.LocalMachine, view, CpuKey, "ProcessorNameString");
            if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
        }
        // Locked-down machines, and ARM64 Windows, can have this key unreadable while WMI still answers.
        if (!string.IsNullOrWhiteSpace(fromWmi)) return fromWmi.Trim();
        var queried = wmi.Query("SELECT Name FROM Win32_Processor", "Name").FirstOrDefault()?.GetValueOrDefault("Name");
        return string.IsNullOrWhiteSpace(queried) ? Core.S.ReportNotAvailable : queried.Trim();
    }

    /// <summary>
    /// The graphics adapters Windows has now, from Win32_VideoController. The driver class keys below
    /// are only the fallback: they keep an entry for an adapter that has been removed from the machine,
    /// so a machine whose card was replaced listed the old one as well as the new one.
    /// </summary>
    private IReadOnlyList<GraphicsAdapterInfo> ReadGraphicsAdapters()
    {
        var live = wmi.Query("SELECT Name,DriverVersion FROM Win32_VideoController", "Name", "DriverVersion")
            .Select(row => new GraphicsAdapterInfo(
                row.GetValueOrDefault("Name", string.Empty).Trim(),
                BlankToNull(row.GetValueOrDefault("DriverVersion"))))
            .Where(adapter => adapter.Name.Length > 0)
            .ToList();
        if (live.Count > 0) return live;

        var adapters = new List<GraphicsAdapterInfo>();
        foreach (var subKey in registry.SubKeyNames(RegistryHive.LocalMachine, GpuClassKey).Where(name => name.Length == 4 && name.All(char.IsDigit)).OrderBy(name => name))
        {
            var path = GpuClassKey + "\\" + subKey;
            var name = registry.ReadString(RegistryHive.LocalMachine, path, "DriverDesc");
            if (string.IsNullOrWhiteSpace(name)) continue;
            adapters.Add(new GraphicsAdapterInfo(name.Trim(), BlankToNull(registry.ReadString(RegistryHive.LocalMachine, path, "DriverVersion"))));
        }
        return adapters;
    }

    private static string? BlankToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>A total across every socket, or null when Windows reported no usable number.</summary>
    private static int? CountAcross(IReadOnlyList<IReadOnlyDictionary<string, string>> rows, string property)
    {
        var total = 0;
        var any = false;
        foreach (var row in rows)
        {
            if (!int.TryParse(row.GetValueOrDefault(property), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0) continue;
            total += value;
            any = true;
        }
        return any ? total : null;
    }

    private static string? TotalText(IReadOnlyList<IReadOnlyDictionary<string, string>> rows, string property) =>
        CountAcross(rows, property)?.ToString(CultureInfo.InvariantCulture);

    private static IReadOnlyList<LocalDriveInfo> ReadDrives()
    {
        var drives = new List<LocalDriveInfo>();
        foreach (var drive in DriveInfo.GetDrives().Where(item => item.DriveType == DriveType.Fixed))
        {
            try
            {
                if (!drive.IsReady)
                {
                    drives.Add(new LocalDriveInfo(drive.Name, null, 0, 0, 0, false, null));
                    continue;
                }
                var freePercent = drive.TotalSize > 0 ? 100.0 * drive.AvailableFreeSpace / drive.TotalSize : 0;
                drives.Add(new LocalDriveInfo(drive.Name, drive.DriveFormat, drive.TotalSize / 1073741824.0, drive.AvailableFreeSpace / 1073741824.0, freePercent, true, null));
            }
            catch (Exception ex)
            {
                drives.Add(new LocalDriveInfo(drive.Name, null, 0, 0, 0, true, ex.Message));
            }
        }
        return drives;
    }
}
