namespace GameLagDoctor.Infrastructure;

/// <summary>
/// How many processors this machine runs, which is not what Environment.ProcessorCount answers: that
/// counts the processors available to this process, so it drops when the process affinity is narrowed,
/// and it stops at one processor group. On a machine with more than 64 logical processors - a 64-core
/// Ryzen or Threadripper, for example - it reports only the 64 in this process's group, and the device
/// report and the core picker would both be wrong on a machine that is simply bigger than this one.
///
/// Every place that prints the machine's processor count reads it here instead.
/// </summary>
public static class ProcessorTopology
{
    /// <summary>Every active logical processor on the machine, across all processor groups.</summary>
    public static int ActiveLogicalProcessors { get; } = ReadCount();

    /// <summary>How many groups Windows split the processors into. More than one means more than 64.</summary>
    public static int GroupCount { get; } = ReadGroupCount();

    private static int ReadCount()
    {
        try
        {
            var count = NativeMethods.GetActiveProcessorCount(NativeMethods.AllProcessorGroups);
            if (count > 0) return (int)count;
        }
        catch { }
        return Environment.ProcessorCount;
    }

    private static int ReadGroupCount()
    {
        try
        {
            var count = NativeMethods.GetActiveProcessorGroupCount();
            if (count > 0) return count;
        }
        catch { }
        return 1;
    }
}
