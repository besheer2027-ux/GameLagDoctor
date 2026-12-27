using System.Runtime.InteropServices;

namespace GameLagDoctor.Infrastructure;

/// <summary>
/// What the monitor showing this window is actually running at, and the highest refresh rate
/// Windows lists for that monitor at the same resolution. A 240 Hz panel running at 60 Hz in
/// Windows settings therefore shows up as exactly that, instead of looking like a 60 Hz panel.
/// </summary>
public sealed record DisplayRefreshInfo(string? DeviceName, int? CurrentHz, int? MaxHz, int Width, int Height)
{
    public static readonly DisplayRefreshInfo Unknown = new(null, null, null, 0, 0);

    /// <summary>Milliseconds per frame at the current refresh rate, or null when it could not be read.</summary>
    public double? FrameBudgetMs => CurrentHz is int hz && hz >= 24 ? 1000.0 / hz : null;
}

public interface IDisplayRefreshReader
{
    DisplayRefreshInfo Read(IntPtr windowHandle);
}

public sealed class DisplayRefreshReader : IDisplayRefreshReader
{
    /// <summary>Below this, Windows is reporting "hardware default" rather than a real rate.</summary>
    private const int MinimumPlausibleHz = 24;
    private const int MaximumModesToList = 512;

    public DisplayRefreshInfo Read(IntPtr windowHandle)
    {
        try
        {
            var monitor = NativeMethods.MonitorFromWindow(windowHandle, NativeMethods.MonitorDefaultToNearest);
            if (monitor == IntPtr.Zero) return DisplayRefreshInfo.Unknown;

            var info = new NativeMethods.MonitorInfoEx { Size = Marshal.SizeOf<NativeMethods.MonitorInfoEx>() };
            if (!NativeMethods.GetMonitorInfo(monitor, ref info) || string.IsNullOrWhiteSpace(info.DeviceName)) return DisplayRefreshInfo.Unknown;

            var device = info.DeviceName;
            var current = new NativeMethods.DevMode { Size = (short)Marshal.SizeOf<NativeMethods.DevMode>() };
            if (!NativeMethods.EnumDisplaySettingsEx(device, NativeMethods.EnumCurrentSettings, ref current, 0)) return DisplayRefreshInfo.Unknown;

            var currentHz = current.DisplayFrequency >= MinimumPlausibleHz ? current.DisplayFrequency : (int?)null;
            var width = current.PelsWidth;
            var height = current.PelsHeight;

            int? maxHz = null;
            for (var index = 0; index < MaximumModesToList; index++)
            {
                var mode = new NativeMethods.DevMode { Size = (short)Marshal.SizeOf<NativeMethods.DevMode>() };
                if (!NativeMethods.EnumDisplaySettingsEx(device, index, ref mode, 0)) break;
                if (mode.PelsWidth != width || mode.PelsHeight != height) continue;
                if (mode.DisplayFrequency < MinimumPlausibleHz) continue;
                if (maxHz is null || mode.DisplayFrequency > maxHz) maxHz = mode.DisplayFrequency;
            }

            return new DisplayRefreshInfo(device, currentHz, maxHz, width, height);
        }
        catch
        {
            return DisplayRefreshInfo.Unknown;
        }
    }
}
