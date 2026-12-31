using System.Diagnostics;
using System.Drawing.Drawing2D;
using GameLagDoctor.Models;

namespace GameLagDoctor.UI;

/// <summary>
/// Frametimes as a line against time, with a dashed reference line at the display's frame
/// budget so a spike is readable at a glance.
///
/// PresentMon delivers its CSV in buffer-sized bursts, so frames reach us in clumps rather
/// than one at a time. Drawing by sample index would make the whole curve jump sideways on
/// every burst. Instead each frame is placed by its own timestamp on PresentMon's clock, and
/// the right-hand edge of the window eases toward the newest frame at paint rate, so the line
/// slides continuously. It draws only what it is handed; nothing is interpolated into the line.
/// </summary>
internal sealed class FrametimeChart : Control
{
    /// <summary>How much history is on screen.</summary>
    private const double WindowMs = 4000;

    /// <summary>Time constant of the edge easing. Slightly longer than a PresentMon burst, so the line never stops moving.</summary>
    private const double EdgeEaseMs = 400;

    private readonly List<FramePoint> samples = new();
    private readonly Font labelFont = new("Segoe UI", 8.5f);
    private readonly Stopwatch clock = Stopwatch.StartNew();

    private double renderEdgeMs;
    private double lastPaintMs;
    private double ceiling;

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

    public void SetSamples(IReadOnlyList<FramePoint> values)
    {
        // The chart is redrawn by its own easing while frames arrive; a pass that carries the
        // same window of frames must not invalidate it again, or the page repaints several times
        // a second for nothing.
        if (values.Count == samples.Count)
        {
            var same = true;
            for (var index = 0; index < values.Count; index++)
            {
                if (values[index] != samples[index]) { same = false; break; }
            }
            if (same) return;
        }
        samples.Clear();
        samples.AddRange(values);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var background = new SolidBrush(Parent?.BackColor ?? Color.Transparent)) g.FillRectangle(background, ClientRectangle);

        var plot = new Rectangle(2, 14, Math.Max(1, Width - 8), Math.Max(1, Height - 24));

        // The scale is taken from the points that are actually inside the window, not from every
        // sample ever collected: a spike that has already scrolled off screen must not keep
        // squashing the curve that is still visible.
        // The vertical floor follows the display, not 60 FPS: on a 240 Hz panel the frame budget
        // is 4.2 ms, and a 33 ms axis would squash the whole curve into the bottom of the chart.
        // Two and a half frame budgets leaves room for a spike to be visible.
        var floor = ReferenceMs is double budget && budget > 0 ? budget * 2.5 : 33.3;
        if (ceiling < floor) ceiling = floor;

        var newestForScale = samples.Count > 0 ? samples[^1].TimeMs : 0;
        var needed = floor;
        foreach (var sample in samples)
        {
            if (newestForScale - sample.TimeMs > WindowMs) continue;
            needed = Math.Max(needed, sample.FrameTimeMs);
        }
        if (needed > ceiling) ceiling = needed * 1.08;
        else if (needed < ceiling * 0.7) ceiling = Math.Max(floor, needed * 1.15);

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

        if (samples.Count < 2)
        {
            using var emptyBrush = new SolidBrush(Accent);
            g.DrawString(ceiling.ToString("0") + " ms", labelFont, emptyBrush, plot.Right - 42, 1f);
            return;
        }

        var nowMs = clock.Elapsed.TotalMilliseconds;
        var delta = lastPaintMs == 0 ? 16 : Math.Min(250, nowMs - lastPaintMs);
        lastPaintMs = nowMs;

        var newest = samples[^1].TimeMs;
        if (renderEdgeMs <= 0 || newest < renderEdgeMs - 1) renderEdgeMs = newest;
        else if (newest > renderEdgeMs) renderEdgeMs += (newest - renderEdgeMs) * (1 - Math.Exp(-delta / EdgeEaseMs));

        var scale = (double)plot.Width / WindowMs;
        var previousState = g.Save();
        g.SetClip(plot);
        using (var pen = new Pen(Accent, 1.6f) { LineJoin = LineJoin.Round })
        {
            PointF? previous = null;
            foreach (var sample in samples)
            {
                var age = renderEdgeMs - sample.TimeMs;
                if (age > WindowMs) { previous = null; continue; }
                var x = (float)(plot.Right - age * scale);
                var y = plot.Bottom - (float)plot.Height * (float)Math.Min(1.0, sample.FrameTimeMs / ceiling);
                var point = new PointF(x, y);
                if (previous.HasValue) g.DrawLine(pen, previous.Value, point);
                previous = point;
            }
        }
        g.Restore(previousState);

        using var scaleBrush = new SolidBrush(Accent);
        g.DrawString(ceiling.ToString("0") + " ms", labelFont, scaleBrush, plot.Right - 42, 1f);
    }
}
