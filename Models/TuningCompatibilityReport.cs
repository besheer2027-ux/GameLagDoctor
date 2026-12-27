namespace GameLagDoctor.Models;

/// <summary>What the overclocking compatibility check found. It never changes hardware.</summary>
public sealed class TuningCompatibilityReport
{
    public string CpuName { get; init; } = "";
    public string? SystemManufacturer { get; init; }
    public string? SystemModel { get; init; }
    public string? BiosVendor { get; init; }
    public string? BiosVersion { get; init; }
    public IReadOnlyList<string> GraphicsAdapters { get; init; } = Array.Empty<string>();
    public CpuTuningVerdict CpuVerdict { get; init; }
    public IReadOnlyList<GpuTuningResult> GpuVerdicts { get; init; } = Array.Empty<GpuTuningResult>();
}

public enum CpuTuningVerdict
{
    /// <summary>Intel model without an unlocked multiplier.</summary>
    LockedIntelModel,
    /// <summary>Intel K/KF/HK/X/XE: Intel XTU could support it, but this app has no verified adapter.</summary>
    IntelXtuWithoutAdapter,
    AmdWithoutVerifiedInterface,
    NoVerifiedInterface
}

public enum GpuTuningVerdict
{
    NoVerifiedClockPath,
    AmdSupportNotVerified,
    NoVerifiedIntelAdapter,
    NoVerifiedVendorAdapter
}

public sealed record GpuTuningResult(string Name, GpuTuningVerdict Verdict);
