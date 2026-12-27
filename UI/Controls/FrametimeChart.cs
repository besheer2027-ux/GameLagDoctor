using System.Drawing.Drawing2D;

namespace GameLagDoctor.UI;

/// <summary>
/// Frametimes as a line, with a reference line at 16.7 ms (60 FPS) so a spike is readable
/// at a glance. It only draws what it is handed; the capture runs on its own thread.
/// </summary>
internal sealed class FrametimeChart : Control
{
    private readonly List<double> samples = new();
    private readonly Font labelFont = new("Segoe UI", 8.5f);
    public Color Accent = Color.FromArgb(74, 155, 255);
    public Color GridColor = Color.FromArgb(30, 43, 63);
    public Color ReferenceColor = Color.FromArgb(120, 200, 170, 90);

    /// <summary>The frame budget of the display, in milliseconds. Null hides the reference line.</summary>
    public double? ReferenceMs;
    public string ReferenceLabel = string.Empty;

    public FrametimeChart()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public void SetSamples(IReadOnlyList<double> values)
    {
        samples.Clear();
        for (var index = 0; index < values.Count; index++) samples.Add(values[index]);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var background = new SolidBrush(Parent?.BackColor ?? Color.Transparent)) g.FillRectangle(background, ClientRectangle);

        var plot = new Rectangle(2, 14, Math.Max(1, Width - 8), Math.Max(1, Height - 24));
        var ceiling = 33.3;
        foreach (var value in samples) ceiling = Math.Max(ceiling, value);

        using (var grid = new Pen(GridColor))
            for (var index = 1; index < 4; index++)
            {
                var y = plot.Top + plot.Height * index / 4;
                g.DrawLine(grid, plot.Left, y, plot.Right, y);
            }

        if (ReferenceMs is double referenceMs && referenceMs > 0)
        {
            var referenceY = plot.Bottom - (float)plot.Height * (float)Math.Min(1.0, referenceMs / ceiling);
            using (var reference = new Pen(ReferenceColor, 1f) { DashStyle = DashStyle.Dash })
                g.DrawLine(reference, plot.Left, referenceY, plot.Right, referenceY);
            if (ReferenceLabel.Length > 0)
                using (var labelBrush = new SolidBrush(ReferenceColor))
                    g.DrawString(ReferenceLabel, labelFont, labelBrush, plot.Left + 2, Math.Max(1f, referenceY - 13f));
        }

        if (samples.Count < 2) return;

        using var pen = new Pen(Accent, 1.6f) { LineJoin = LineJoin.Round };
        PointF? previous = null;
        for (var index = 0; index < samples.Count; index++)
        {
            var x = plot.Left + (float)plot.Width * index / Math.Max(1, samples.Count - 1);
            var y = plot.Bottom - (float)plot.Height * (float)Math.Min(1.0, samples[index] / ceiling);
            var point = new PointF(x, y);
            if (previous.HasValue) g.DrawLine(pen, previous.Value, point);
            previous = point;
        }

        using var scaleBrush = new SolidBrush(Accent);
        g.DrawString(ceiling.ToString("0") + " ms", labelFont, scaleBrush, plot.Right - 42, 1f);
    }
}
