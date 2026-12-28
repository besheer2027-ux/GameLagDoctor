using System.Drawing.Drawing2D;

namespace GameLagDoctor.UI;

internal enum NavGlyph { Home, Device, Diagnostics, LiveMonitor, Boost, Profiles, Network, Assistant, Security, Processor, Memory, System }

/// <summary>One sidebar entry: icon, label, hover tint and the pulse dot on the active page.</summary>
internal sealed class NavButton : Control
{
    public NavGlyph Icon;
    public bool Active;
    public Color Accent = Color.FromArgb(74, 155, 255);
    public Color IdleText = Color.FromArgb(158, 174, 198);
    public Color ActiveText = Color.FromArgb(241, 246, 255);
    public Color BaseBack = Color.FromArgb(14, 22, 38);
    public Color HoverBack = Color.FromArgb(21, 31, 49);
    public bool BarOnRight;

    /// <summary>True while the pointer is over this button, so the window can animate only then.</summary>
    public bool IsHovered => inside;
    public float Phase;
    private float hover;
    private bool inside;

    public NavButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = BaseBack;
    }

    public void Tick(float phase)
    {
        Phase = phase;
        var target = inside ? 1f : 0f;
        var moving = Math.Abs(hover - target) > 0.02f;
        if (moving)
        {
            hover += (target - hover) * 0.28f;
            if (Math.Abs(hover - target) <= 0.02f) hover = target;
        }
        if (moving || Active) Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { inside = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { inside = false; base.OnMouseLeave(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var back = UiGeometry.Blend(BaseBack, HoverBack, Active ? Math.Max(hover, 0.55f) : hover);
        using (var path = UiGeometry.RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), 12))
        using (var brush = new SolidBrush(back))
            g.FillPath(brush, path);
        if (Active || hover > 0.02f)
        {
            using var tintPath = UiGeometry.RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), 12);
            using var tint = new SolidBrush(Color.FromArgb(Active ? 34 : (int)(16 * hover), Accent));
            g.FillPath(tint, tintPath);
        }
        var barAlpha = Active ? 255 : (int)(110 * hover);
        if (barAlpha > 0)
        {
            using var brush = new SolidBrush(Color.FromArgb(barAlpha, Accent));
            g.FillRectangle(brush, BarOnRight ? Width - 4 : 0, 9, 4, Height - 18);
        }
        var iconColor = UiGeometry.Blend(IdleText, Accent, Active ? 1f : hover);
        var iconBox = new RectangleF(BarOnRight ? Width - 48 : 18, (Height - 22) / 2f, 22, 22);
        NavIcons.Draw(g, Icon, iconBox, iconColor, 1f + 0.12f * (Active ? 1f : hover));
        var textColor = UiGeometry.Blend(IdleText, ActiveText, Active ? 1f : hover);
        var textRect = BarOnRight ? new Rectangle(10, 0, Width - 58, Height) : new Rectangle(50, 0, Width - 58, Height);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | (BarOnRight ? TextFormatFlags.Right : TextFormatFlags.Left);
        TextRenderer.DrawText(g, Text, Font, textRect, textColor, flags);
        if (Active)
        {
            var radius = 3.2f + 1.1f * (float)Math.Sin(Phase);
            var centreX = BarOnRight ? 12f : Width - 14f;
            using var dot = new SolidBrush(Color.FromArgb(200, Accent));
            g.FillEllipse(dot, centreX - radius, Height / 2f - radius, radius * 2, radius * 2);
        }
    }
}

internal static class NavIcons
{
    public static void Draw(Graphics g, NavGlyph glyph, RectangleF box, Color color, float scale)
    {
        var state = g.Save();
        var size = Math.Min(box.Width, box.Height) * Math.Clamp(scale, 0.7f, 1.4f);
        var centreX = box.X + box.Width / 2f;
        var centreY = box.Y + box.Height / 2f;
        g.TranslateTransform(centreX - size / 2f, centreY - size / 2f);
        g.ScaleTransform(size / 24f, size / 24f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var path = new GraphicsPath();
        switch (glyph)
        {
            case NavGlyph.Home:
                path.AddLine(3.5f, 11f, 12f, 3.5f);
                path.AddLine(12f, 3.5f, 20.5f, 11f);
                path.AddLine(6f, 10.5f, 6f, 20f);
                path.AddLine(6f, 20f, 18f, 20f);
                path.AddLine(18f, 20f, 18f, 10.5f);
                g.DrawPath(pen, path);
                break;
            case NavGlyph.Device:
                using (var screen = UiGeometry.RoundedPath(new Rectangle(3, 4, 18, 12), 2)) g.DrawPath(pen, screen);
                g.DrawLine(pen, 12f, 16f, 12f, 20f);
                g.DrawLine(pen, 8f, 20.5f, 16f, 20.5f);
                break;
            case NavGlyph.LiveMonitor:
                path.AddLine(2.5f, 19f, 2.5f, 15f);
                path.AddLine(7.5f, 19f, 7.5f, 10f);
                path.AddLine(12.5f, 19f, 12.5f, 6f);
                path.AddLine(17.5f, 19f, 17.5f, 12f);
                path.AddLine(21.5f, 19f, 21.5f, 4f);
                g.DrawPath(pen, path);
                break;
            case NavGlyph.Diagnostics:
                path.AddLine(2.5f, 13f, 6.5f, 13f);
                path.AddLine(6.5f, 13f, 9.5f, 6f);
                path.AddLine(9.5f, 6f, 13f, 18.5f);
                path.AddLine(13f, 18.5f, 16f, 11f);
                path.AddLine(16f, 11f, 21.5f, 11f);
                g.DrawPath(pen, path);
                break;
            case NavGlyph.Boost:
                path.AddLine(13.5f, 2.5f, 6f, 13.5f);
                path.AddLine(6f, 13.5f, 11.5f, 13.5f);
                path.AddLine(11.5f, 13.5f, 9.5f, 21.5f);
                path.AddLine(9.5f, 21.5f, 18f, 10.5f);
                path.AddLine(18f, 10.5f, 12.5f, 10.5f);
                path.AddLine(12.5f, 10.5f, 13.5f, 2.5f);
                path.CloseFigure();
                g.DrawPath(pen, path);
                break;
            case NavGlyph.Profiles:
                using (var pad = UiGeometry.RoundedPath(new Rectangle(2, 7, 20, 10), 5)) g.DrawPath(pen, pad);
                g.DrawLine(pen, 7f, 10f, 7f, 14f);
                g.DrawLine(pen, 5f, 12f, 9f, 12f);
                g.DrawEllipse(pen, 14.6f, 10.8f, 1.8f, 1.8f);
                g.DrawEllipse(pen, 17.2f, 12.4f, 1.8f, 1.8f);
                break;
            case NavGlyph.Network:
                g.DrawEllipse(pen, 3.5f, 3.5f, 17f, 17f);
                g.DrawArc(pen, 8.6f, 3.5f, 6.8f, 17f, 90f, 180f);
                g.DrawLine(pen, 3.5f, 12f, 20.5f, 12f);
                break;
            case NavGlyph.Assistant:
                path.AddLine(12f, 2.5f, 14.2f, 9.2f);
                path.AddLine(14.2f, 9.2f, 21f, 11.5f);
                path.AddLine(21f, 11.5f, 14.2f, 13.8f);
                path.AddLine(14.2f, 13.8f, 12f, 20.5f);
                path.AddLine(12f, 20.5f, 9.8f, 13.8f);
                path.AddLine(9.8f, 13.8f, 3f, 11.5f);
                path.AddLine(3f, 11.5f, 9.8f, 9.2f);
                path.AddLine(9.8f, 9.2f, 12f, 2.5f);
                path.CloseFigure();
                g.DrawPath(pen, path);
                break;
            case NavGlyph.Processor:
                // A chip with its pins, drawn at the same weight as the sidebar set.
                using (var die = UiGeometry.RoundedPath(new Rectangle(7, 7, 10, 10), 2)) g.DrawPath(pen, die);
                g.DrawLine(pen, 10f, 7f, 10f, 4f);
                g.DrawLine(pen, 14f, 7f, 14f, 4f);
                g.DrawLine(pen, 10f, 17f, 10f, 20f);
                g.DrawLine(pen, 14f, 17f, 14f, 20f);
                g.DrawLine(pen, 7f, 10f, 4f, 10f);
                g.DrawLine(pen, 7f, 14f, 4f, 14f);
                g.DrawLine(pen, 17f, 10f, 20f, 10f);
                g.DrawLine(pen, 17f, 14f, 20f, 14f);
                break;
            case NavGlyph.Memory:
                // A memory module: body, three chips, and the contact pins along the bottom.
                using (var body = UiGeometry.RoundedPath(new Rectangle(3, 7, 18, 9), 2)) g.DrawPath(pen, body);
                g.DrawLine(pen, 8f, 10f, 8f, 13f);
                g.DrawLine(pen, 12f, 10f, 12f, 13f);
                g.DrawLine(pen, 16f, 10f, 16f, 13f);
                g.DrawLine(pen, 7f, 16f, 7f, 19f);
                g.DrawLine(pen, 12f, 16f, 12f, 19f);
                g.DrawLine(pen, 17f, 16f, 17f, 19f);
                break;
            case NavGlyph.System:
                // Three stacked layers: the machine's parts seen as one system.
                using (var top = UiGeometry.RoundedPath(new Rectangle(4, 4, 16, 5), 1)) g.DrawPath(pen, top);
                using (var middle = UiGeometry.RoundedPath(new Rectangle(4, 10, 16, 5), 1)) g.DrawPath(pen, middle);
                using (var bottom = UiGeometry.RoundedPath(new Rectangle(4, 16, 16, 4), 1)) g.DrawPath(pen, bottom);
                break;
            case NavGlyph.Security:
                path.AddLine(12f, 3f, 19.5f, 6f);
                path.AddLine(19.5f, 6f, 19.5f, 12.5f);
                path.AddBezier(19.5f, 12.5f, 19.5f, 17f, 16f, 20f, 12f, 21.5f);
                path.AddBezier(12f, 21.5f, 8f, 20f, 4.5f, 17f, 4.5f, 12.5f);
                path.AddLine(4.5f, 12.5f, 4.5f, 6f);
                path.AddLine(4.5f, 6f, 12f, 3f);
                g.DrawPath(pen, path);
                break;
        }
        g.Restore(state);
    }
}
