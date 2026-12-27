namespace GameLagDoctor.Models;

/// <summary>The deeper RAM reading: SPD data, plus the authenticity hints built from it.</summary>
public sealed class MemoryDetail
{
    public static readonly MemoryDetail NotRead = new() { Read = false };

    public bool Read { get; init; }
    public IReadOnlyList<MemoryModuleDetail> Modules { get; init; } = Array.Empty<MemoryModuleDetail>();
    public IReadOnlyList<MemoryFlag> Flags { get; init; } = Array.Empty<MemoryFlag>();
    public IReadOnlyList<string> Brands { get; init; } = Array.Empty<string>();
    public bool SameModelAcrossModules { get; init; }
    public int ModuleCount { get; init; }
}

/// <summary>Names stay in the model; anything the reader must see in their own language is a flag or a key.</summary>
public sealed record MemoryModuleDetail(
    string Slot,
    double CapacityGb,
    string TypeName,
    int TypeCode,
    string FormFactorName,
    int FormFactorCode,
    string? Manufacturer,
    string? PartNumber,
    string? RatedMhz,
    string? RunningMhz);

public enum MemoryFlagKind { NoBrand, NoPartNumber, UnexpectedPartPattern, RunningBelowRated }

public sealed record MemoryFlag(
    MemoryFlagKind Kind,
    string Slot,
    string? PartNumber = null,
    string? Manufacturer = null,
    int RunningMhz = 0,
    int RatedMhz = 0);
