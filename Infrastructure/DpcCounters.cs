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
///
/// Each counter is added on its own and each read is reported on its own: if Windows does not
/// publish one of them, the card shows that part as missing instead of printing a zero that
/// would look like a quiet result.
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
    private IntPtr dpcTimeCounter;
    private IntPtr interruptTimeCounter;
    private IntPtr dpcRateCounter;
    private IntPtr interruptRateCounter;

    public bool IsAvailable { get; private set; }

    public DpcCounters()
    {
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return;
            if (PdhAddEnglishCounter(query, DpcTimePath, IntPtr.Zero, out dpcTimeCounter) != 0) dpcTimeCounter = IntPtr.Zero;
            if (PdhAddEnglishCounter(query, InterruptTimePath, IntPtr.Zero, out interruptTimeCounter) != 0) interruptTimeCounter = IntPtr.Zero;
            if (PdhAddEnglishCounter(query, DpcRatePath, IntPtr.Zero, out dpcRateCounter) != 0) dpcRateCounter = IntPtr.Zero;
            if (PdhAddEnglishCounter(query, InterruptRatePath, IntPtr.Zero, out interruptRateCounter) != 0) interruptRateCounter = IntPtr.Zero;

            if (dpcTimeCounter == IntPtr.Zero && interruptTimeCounter == IntPtr.Zero
                && dpcRateCounter == IntPtr.Zero && interruptRateCounter == IntPtr.Zero)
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
        if (query == IntPtr.Zero) return DpcReading.Unavailable;
        try
        {
            if (PdhCollectQueryData(query) != 0) return DpcReading.Unavailable;

            var dpc = dpcTimeCounter != IntPtr.Zero ? ReadArray(dpcTimeCounter) : null;
            var interrupt = interruptTimeCounter != IntPtr.Zero ? ReadArray(interruptTimeCounter) : null;

            // Processor Information instances are named "0,0", "0,1", "0,_Total" and "_Total",
            // so the total is matched by its last comma segment, not by the whole name.
            var dpcPercent = TotalOf(dpc);
            var interruptPercent = TotalOf(interrupt);

            double? worstShare = null;
            var worstCore = 0;
            if (dpc is not null)
            {
                foreach (var pair in dpc)
                {
                    if (IsTotalInstance(pair.Key)) continue;
                    if (worstShare is null || pair.Value > worstShare.Value)
                    {
                        worstShare = pair.Value;
                        worstCore = ParseCoreIndex(pair.Key);
                    }
                }
            }

            var dpcRate = dpcRateCounter != IntPtr.Zero ? ReadSingle(dpcRateCounter) : null;
            var interruptRate = interruptRateCounter != IntPtr.Zero ? ReadSingle(interruptRateCounter) : null;

            var any = dpcPercent is not null || interruptPercent is not null || dpcRate is not null || interruptRate is not null;
            return new DpcReading(dpcPercent, interruptPercent, worstCore, worstShare, dpcRate, interruptRate, any);
        }
        catch
        {
            return DpcReading.Unavailable;
        }
    }

    private static bool IsTotalInstance(string instance)
    {
        var parts = instance.Split(',');
        return parts[^1].Trim().Equals("_Total", StringComparison.OrdinalIgnoreCase);
    }

    private static int ParseCoreIndex(string instance)
    {
        var parts = instance.Split(',');
        var tail = parts[^1];
        return int.TryParse(tail, out var value) ? value : 0;
    }

    private static double? TotalOf(Dictionary<string, double>? values)
    {
        if (values is null) return null;
        foreach (var pair in values)
        {
            if (IsTotalInstance(pair.Key)) return pair.Value;
        }
        return null;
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

    /// <summary>Null when the counter has no usable sample yet - which is not the same as zero.</summary>
    private static double? ReadSingle(IntPtr counter)
    {
        if (PdhGetFormattedCounterValue(counter, PdhFormatDouble, out _, out var value) != 0) return null;
        if (value.CStatus != 0) return null;
        if (double.IsNaN(value.DoubleValue) || double.IsInfinity(value.DoubleValue)) return null;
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
