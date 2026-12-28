using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameLagDoctor.Core;

/// <summary>
/// Where the overlay sits, how big it is and which numbers it shows. Kept per monitor so a
/// second screen does not inherit the first screen's corner, and clamped on load so a monitor
/// that is no longer connected can never leave the panel off screen.
/// </summary>
public sealed class OverlaySettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public bool Visible { get; set; }

    /// <summary>Locked means clicks pass through to the game; unlocked means it can be dragged.</summary>
    public bool Locked { get; set; } = true;

    /// <summary>The monitor the overlay was last on, by device name.</summary>
    public string? Screen { get; set; }

    public int X { get; set; } = 40;
    public int Y { get; set; } = 40;

    /// <summary>1.0 is the base size; the panel is drawn at this scale.</summary>
    public float Scale { get; set; } = 1.0f;

    /// <summary>How solid the panel's own background is, as a percentage.</summary>
    public int OpacityPercent { get; set; } = 88;

    public bool ShowFps { get; set; } = true;
    public bool ShowOnePercentLow { get; set; } = true;
    public bool ShowFrameTime { get; set; } = true;
    public bool ShowWorstFrame { get; set; }

    /// <summary>The last place the panel was put on each monitor, keyed by device name.</summary>
    public Dictionary<string, OverlayPosition> Positions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public sealed class OverlayPosition
    {
        public int X { get; set; }
        public int Y { get; set; }
    }

    /// <summary>True when at least one number is switched on; an empty panel is never drawn.</summary>
    [JsonIgnore]
    public bool HasAnyMetric => ShowFps || ShowOnePercentLow || ShowFrameTime || ShowWorstFrame;

    public OverlaySettings Clamped()
    {
        Scale = Math.Clamp(float.IsFinite(Scale) ? Scale : 1f, 0.7f, 2.2f);
        OpacityPercent = Math.Clamp(OpacityPercent, 25, 100);
        Positions ??= new Dictionary<string, OverlayPosition>(StringComparer.OrdinalIgnoreCase);
        if (!HasAnyMetric) ShowFps = true;
        // It always comes back locked: an unlocked panel would sit over the game taking clicks.
        Locked = true;
        return this;
    }

    public static OverlaySettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<OverlaySettings>(File.ReadAllText(path), Json);
                if (loaded is not null) return loaded.Clamped();
            }
        }
        catch { /* an unreadable file falls back to the defaults, never to a crash */ }
        return new OverlaySettings();
    }

    public void Save(string path)
    {
        try
        {
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, path, true);
        }
        catch { /* a preference that cannot be written must not take the app down */ }
    }

    /// <summary>Remembers this position for the monitor it was dropped on.</summary>
    public void RememberPosition(string? screen, Point location)
    {
        X = location.X;
        Y = location.Y;
        if (string.IsNullOrWhiteSpace(screen)) return;
        Screen = screen;
        Positions[screen!] = new OverlayPosition { X = location.X, Y = location.Y };
    }

    /// <summary>The remembered position for a monitor, when there is one.</summary>
    public Point? PositionFor(string? screen)
    {
        if (string.IsNullOrWhiteSpace(screen)) return null;
        return Positions.TryGetValue(screen!, out var position) ? new Point(position.X, position.Y) : null;
    }
}
