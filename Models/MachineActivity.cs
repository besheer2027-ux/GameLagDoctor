namespace GameLagDoctor.Models;

/// <summary>One process as the machine reports it at one moment.</summary>
public sealed record LiveProcessSample(string Name, int ProcessId, double CpuPercent, double MemoryMb);

/// <summary>
/// What the machine is doing right now, read from the process list: the apps using the most
/// CPU and the most memory. Percent CPU is share of the whole machine (all cores), measured
/// from the change in each process's processor time between two samples, so it is a real
/// measurement and not an estimate.
/// </summary>
public sealed record MachineActivity(
    IReadOnlyList<LiveProcessSample> TopCpu,
    IReadOnlyList<LiveProcessSample> TopMemory,
    DateTime SampledAt,
    int ProcessCount)
{
    public static readonly MachineActivity Empty = new(
        Array.Empty<LiveProcessSample>(),
        Array.Empty<LiveProcessSample>(),
        DateTime.MinValue,
        0);

    /// <summary>True once two samples exist, which is when CPU percentages become real deltas.</summary>
    public bool HasCpu => TopCpu.Count > 0;
}
