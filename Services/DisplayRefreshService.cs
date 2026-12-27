using GameLagDoctor.Infrastructure;

namespace GameLagDoctor.Services;

/// <summary>
/// Caches the display reading for a few seconds, because the Live Monitor refreshes twelve
/// times a second and enumerating every display mode that often would be wasteful.
/// </summary>
public sealed class DisplayRefreshService
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(5);

    private readonly IDisplayRefreshReader reader;
    private DisplayRefreshInfo cached = DisplayRefreshInfo.Unknown;
    private DateTime readAt = DateTime.MinValue;

    public DisplayRefreshService(IDisplayRefreshReader reader) => this.reader = reader;

    public DisplayRefreshInfo Read(IntPtr windowHandle)
    {
        if (DateTime.UtcNow - readAt < CacheLifetime) return cached;
        cached = reader.Read(windowHandle);
        readAt = DateTime.UtcNow;
        return cached;
    }

    public void Invalidate() => readAt = DateTime.MinValue;
}
