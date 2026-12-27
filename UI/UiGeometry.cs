using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;

namespace GameLagDoctor.UI;

/// <summary>Rounded corners and region clipping, shared by the cards and buttons.</summary>
internal static class UiGeometry
{
    public static GraphicsPath RoundedPath(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var size = Math.Max(1, radius * 2);
        path.AddArc(bounds.X, bounds.Y, size, size, 180, 90);
        path.AddArc(bounds.Right - size, bounds.Y, size, size, 270, 90);
        path.AddArc(bounds.Right - size, bounds.Bottom - size, size, size, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - size, size, size, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// The size each control's region was last built for. Setting Control.Region calls
    /// SetWindowRgn and invalidates the control, and a layout pass fires SizeChanged several
    /// times per card, so without this the app rebuilt and re-applied every region many times
    /// per page switch - which is where the stutter on navigation came from.
    /// </summary>
    private static readonly ConditionalWeakTable<Control, object> AppliedRegions = new();

    private sealed class RegionState
    {
        public Size Size;
        public int Radius;
    }

    public static void ApplyRoundedRegion(Control control, int radius)
    {
        if (control.Width < 1 || control.Height < 1) return;

        var state = (RegionState)AppliedRegions.GetValue(control, _ => new RegionState());
        var size = control.Size;
        if (state.Size == size && state.Radius == radius && control.Region is not null) return;
        state.Size = size;
        state.Radius = radius;
        using var path = new GraphicsPath();
        var diameter = radius * 2;
        var bounds = new Rectangle(0, 0, control.Width, control.Height);
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        var previous = control.Region;
        control.Region = new Region(path);
        previous?.Dispose();
    }

    public static Color Blend(Color from, Color to, float amount)
    {
        var t = Math.Clamp(amount, 0f, 1f);
        return Color.FromArgb(
            (int)(from.A + (to.A - from.A) * t),
            (int)(from.R + (to.R - from.R) * t),
            (int)(from.G + (to.G - from.G) * t),
            (int)(from.B + (to.B - from.B) * t));
    }
}
