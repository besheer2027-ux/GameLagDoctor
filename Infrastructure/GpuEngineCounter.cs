using System.Runtime.InteropServices;

namespace GameLagDoctor.Infrastructure;

/// <summary>
/// GPU utilisation from the Windows performance counters, which every modern driver already
/// publishes. No driver of our own is installed and nothing is hooked into the game.
/// The counter lists one instance per engine per process, so the sum is filtered to the
/// engine type and, when a process is known, to that process.
/// </summary>
public sealed class GpuEngineCounter : IDisposable
{
    private const string ThreeDEngineCounter = @"\GPU Engine(*engtype_3D)\Utilization Percentage";
    private const uint PdhFormatDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhNoData = 0x800007D5;

    private IntPtr query;
    private IntPtr counter;
    private bool primed;

    public bool IsAvailable { get; private set; }

    public GpuEngineCounter()
    {
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return;
            if (PdhAddEnglishCounter(query, ThreeDEngineCounter, IntPtr.Zero, out counter) != 0)
            {
                PdhCloseQuery(query);
                query = IntPtr.Zero;
                return;
            }
            // A rate counter needs one sample before it can report anything.
            PdhCollectQueryData(query);
            primed = true;
            IsAvailable = true;
        }
        catch
        {
            IsAvailable = false;
        }
    }

    /// <summary>Percentage of the 3D engine in use, summed over the matching instances.</summary>
    public double? Read(int? processId)
    {
        if (!IsAvailable || !primed) return null;
        try
        {
            if (PdhCollectQueryData(query) != 0) return null;

            uint size = 0;
            uint count = 0;
            var status = PdhGetFormattedCounterArray(counter, PdhFormatDouble, ref size, out count, IntPtr.Zero);
            // No data is not zero: with no engine instances there is nothing to report, and a
            // zero here would read on the page as "the GPU is idle" rather than "unknown".
            if (status == PdhNoData) return null;
            if (status != PdhMoreData || size == 0) return null;

            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                status = PdhGetFormattedCounterArray(counter, PdhFormatDouble, ref size, out count, buffer);
                if (status != 0) return null;

                var itemSize = Marshal.SizeOf<PdhCounterValueItem>();
                // The highest single engine instance, not the sum: two processes rendering in 3D
                // at 60% each are two GPUs at 60%, not one GPU at 120%.
                var highest = 0.0;
                var matched = 0;
                for (var index = 0; index < count; index++)
                {
                    var item = Marshal.PtrToStructure<PdhCounterValueItem>(buffer + index * itemSize);
                    if (item.Value.CStatus != 0) continue;
                    var name = Marshal.PtrToStringUni(item.Name) ?? string.Empty;
                    if (processId is int pid && !name.Contains("pid_" + pid + "_", StringComparison.OrdinalIgnoreCase)) continue;
                    if (item.Value.DoubleValue > highest) highest = item.Value.DoubleValue;
                    matched++;
                }
                // A process we were told to follow that has no engine instance is unknown, not 0%.
                if (matched == 0) return null;
                return Math.Clamp(highest, 0, 100);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return null;
        }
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
    private static extern uint PdhCloseQuery(IntPtr query);
}
