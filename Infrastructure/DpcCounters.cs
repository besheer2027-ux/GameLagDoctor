using System.Runtime.InteropServices;
using GameLagDoctor.Models;

namespace GameLagDoctor.Infrastructure;

/// <summary>
/// DPC and interrupt load from the Windows performance counters, which the kernel publishes
/// itself. No driver of ours, nothing hooked, nothing installed.
///
/// The counters come from the "Processor Information" set rather than the older "Processor"
/// set: on a multi-core machine "Processor" reports DPC time as if every core were one, which
/// makes the figure useless. These are shares of processor time and event rates - how busy the
/// machine is with deferred work - not the duration of any single DPC.
/// </summary>
public sealed class DpcCounters : IDisposable
{
    private const string DpcTimePath = @"\Processor Information(*)\% DPC Time";
    private const string InterruptTimePath = @"\Processor Information(*)\% Interrupt Time";
    private const string DpcRatePath = @"\Processor Information(_Total)\DPC Rate";
    private const string InterruptRatePath = @"\Processor Information(_Total)\Interrupts/sec";

    private const uint PdhFormatDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhNoData = 0x800007D5;

    private IntPtr query;
    private IntPtr dpcTime;
    private IntPtr interruptTime;
    private IntPtr dpcRate;
    private IntPtr interruptRate;

    public bool IsAvailable { get; private set; }

    public DpcCounters()
    {
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return;
            var ok = PdhAddEnglishCounter(query, DpcTimePath, IntPtr.Zero, out dpcTime) == 0
                     && PdhAddEnglishCounter(query, InterruptTimePath, IntPtr.Zero, out interruptTime) == 0
                     && PdhAddEnglishCounter(query, DpcRatePath, IntPtr.Zero, out dpcRate) == 0
                     && PdhAddEnglishCounter(query, InterruptRatePath, IntPtr.Zero, out interruptRate) == 0;
            if (!ok)
            {
                PdhCloseQuery(query);
                query = IntPtr.Zero;
                return;
            }
            PdhCollectQueryData(query);
            IsAvailable = true;
        }
        catch
        {
            IsAvailable = false;
        }
    }

    /// <summary>One reading. Percentages are of total processor time across every core.</summary>
    public DpcReading Read()
    {
        if (!IsAvailable) return DpcReading.Unavailable;
        try
        {
            if (PdhCollectQueryData(query) != 0) return DpcReading.Unavailable;

            var dpc = ReadArray(dpcTime);
            var interrupt = ReadArray(interruptTime);
            if (dpc is null || interrupt is null) return DpcReading.Unavailable;

            var worstCore = 0;
            var worstShare = 0.0;
            foreach (var pair in dpc)
            {
                if (pair.Key == "_Total") continue;
                if (pair.Value > worstShare) { worstShare = pair.Value; worstCore = ParseCoreIndex(pair.Key); }
            }

            return new DpcReading(
                Total: dpc.TryGetValue("_Total", out var dpcTotal) ? dpcTotal : 0,
                InterruptTotal: interrupt.TryGetValue("_Total", out var interruptTotal) ? interruptTotal : 0,
                WorstCore: worstCore,
                WorstCoreDpc: worstShare,
                DpcRate: ReadSingle(dpcRate),
                InterruptsPerSecond: ReadSingle(interruptRate),
                Available: true);
        }
        catch
        {
            return DpcReading.Unavailable;
        }
    }

    private static int ParseCoreIndex(string instance)
    {
        var parts = instance.Split(',');
        var tail = parts[^1];
        return int.TryParse(tail, out var value) ? value : 0;
    }

    private Dictionary<string, double>? ReadArray(IntPtr counter)
    {
        uint size = 0;
        uint count = 0;
        var status = PdhGetFormattedCounterArray(counter, PdhFormatDouble, ref size, out count, IntPtr.Zero);
        if (status == PdhNoData) return new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (status != PdhMoreData || size == 0) return null;

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            status = PdhGetFormattedCounterArray(counter, PdhFormatDouble, ref size, out count, buffer);
            if (status != 0) return null;

            var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var itemSize = Marshal.SizeOf<PdhCounterValueItem>();
            for (var index = 0; index < count; index++)
            {
                var item = Marshal.PtrToStructure<PdhCounterValueItem>(buffer + index * itemSize);
                if (item.Value.CStatus != 0) continue;
                var name = Marshal.PtrToStringUni(item.Name) ?? string.Empty;
                if (name.Length == 0) continue;
                values[name] = Math.Clamp(item.Value.DoubleValue, 0, 100);
            }
            return values;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static double ReadSingle(IntPtr counter)
    {
        if (PdhGetFormattedCounterValue(counter, PdhFormatDouble, out _, out var value) != 0) return 0;
        if (value.CStatus != 0) return 0;
        return value.DoubleValue < 0 ? 0 : value.DoubleValue;
    }

    public void Dispose()
    {
        if (query != IntPtr.Zero)
        {
            try { PdhCloseQuery(query); } catch { }
            query = IntPtr.Zero;
        }
        IsAvailable = false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhCounterValue
    {
        public uint CStatus;
        public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhCounterValueItem
    {
        public IntPtr Name;
        public PdhCounterValue Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string counterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PdhCounterValue value);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
