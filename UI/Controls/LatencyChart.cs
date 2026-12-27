using System.Drawing.Drawing2D;

namespace GameLagDoctor.UI;

/// <summary>The ping chart on the network page: the last 150 samples, scaled to the worst one.</summary>
internal sealed class LatencyChart : Control
{
    private readonly List<int> samples = new();
    public Color Accent = Color.FromArgb(74, 155, 255);
    public Color GridColor = Color.FromArgb(30, 43, 63);
    private readonly Font labelFont = new("Segoe UI", 8.5f);

    public LatencyChart()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public void Add(int value)
    {
        samples.Add(value);
        if (samples.Count > 150) samples.RemoveAt(0);
        Invalidate();
    }

    public void Clear()
    {
        samples.Clear();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var background = new SolidBrush(Parent?.BackColor ?? Color.Transparent)) g.FillRectangle(background, ClientRectangle);
        var plot = new Rectangle(2, 14, Math.Max(1, Width - 8), Math.Max(1, Height - 20));
        using (var grid = new Pen(GridColor))
            for (var i = 1; i < 4; i++)
            {
                var y = plot.Top + plot.Height * i / 4;
                g.DrawLine(grid, plot.Left, y, plot.Right, y);
            }
        if (samples.Count < 2) return;
        var max = Math.Max(20, samples.Where(value => value >= 0).DefaultIfEmpty(20).Max());
        using var pen = new Pen(Accent, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        PointF? previous = null;
        for (var i = 0; i < samples.Count; i++)
        {
            var value = samples[i];
            var x = plot.Left + (float)plot.Width * i / Math.Max(1, samples.Count - 1);
            if (value < 0) { previous = null; continue; }
            var y = plot.Bottom - (float)plot.Height * Math.Min(1f, value / (float)max);
            var point = new PointF(x, y);
            if (previous.HasValue) g.DrawLine(pen, previous.Value, point);
            previous = point;
        }
        using var labelBrush = new SolidBrush(Accent);
        g.DrawString(max + " ms", labelFont, labelBrush, plot.Left + 2, 1f);
    }
}
