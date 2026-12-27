using System.Drawing.Drawing2D;

namespace GameLagDoctor.UI;

internal sealed class BufferedPanel : Panel
{
    public BufferedPanel() { DoubleBuffered = true; }
}

internal sealed class GradientPanel : Panel
{
    public Color TopColor = Color.Black;
    public Color BottomColor = Color.Black;

    public GradientPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var bounds = ClientRectangle;
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using var brush = new LinearGradientBrush(new Rectangle(0, 0, bounds.Width, Math.Max(2, bounds.Height)), TopColor, BottomColor, 90f);
        e.Graphics.FillRectangle(brush, bounds);
    }
}

internal sealed class PillButton : Button
{
    public Color FillTop = Color.FromArgb(96, 162, 255);
    public Color FillBottom = Color.FromArgb(64, 112, 245);
    public Color OutlineColor = Color.Transparent;
    public Color TextColor = Color.White;
    public bool Primary = true;
    private bool hover;
    private bool pressed;

    public PillButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var background = new SolidBrush(Parent?.BackColor ?? Color.Transparent)) g.FillRectangle(background, ClientRectangle);
        var face = new Rectangle(0, 0, Width - 1, Height - 1);
        var top = Primary ? (hover ? ControlPaint.Light(FillTop, 0.14f) : FillTop) : (hover ? ControlPaint.Light(FillBottom, 0.22f) : FillBottom);
        var bottom = Primary ? (hover ? ControlPaint.Light(FillBottom, 0.14f) : FillBottom) : (hover ? ControlPaint.Light(FillBottom, 0.22f) : FillBottom);
        if (pressed)
        {
            top = ControlPaint.Dark(top, 0.08f);
            bottom = ControlPaint.Dark(bottom, 0.08f);
        }
        using (var path = UiGeometry.RoundedPath(face, 12))
        using (var brush = new LinearGradientBrush(face, top, bottom, 90f))
            g.FillPath(brush, path);
        if (OutlineColor.A > 0)
        {
            using var path = UiGeometry.RoundedPath(face, 12);
            using var pen = new Pen(OutlineColor);
            g.DrawPath(pen, path);
        }
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, Text, Font, face, TextColor, flags);
    }
}
