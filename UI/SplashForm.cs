using System.Drawing.Drawing2D;

namespace GameLagDoctor.UI;

/// <summary>
/// The first thing the user sees: a short, calm entrance that makes the app feel deliberate
/// instead of popping open. It fades in, shows the pulse mark, fills a bar, then hands over.
/// </summary>
internal sealed class SplashForm : Form
{
    private readonly System.Windows.Forms.Timer animator = new() { Interval = 30 };
    private float phase;
    private float progress;
    private float fade;

    public SplashForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        Size = new Size(600, 350);
        BackColor = Color.FromArgb(8, 12, 22);
        DoubleBuffered = true;
        Opacity = 0;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        animator.Tick += (_, _) =>
        {
            phase += 0.07f;
            if (phase > MathF.PI * 2) phase -= MathF.PI * 2;
            fade = Math.Min(1f, fade + 0.07f);
            progress = Math.Min(1f, progress + 0.014f);
            Opacity = fade;
            Invalidate();
        };
        Shown += (_, _) => animator.Start();
        FormClosed += (_, _) => { animator.Stop(); animator.Dispose(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var background = new SolidBrush(BackColor)) g.FillRectangle(background, ClientRectangle);
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = UiGeometry.RoundedPath(bounds, 24))
        using (var brush = new LinearGradientBrush(bounds, Color.FromArgb(23, 38, 64), Color.FromArgb(10, 15, 26), 55f))
            g.FillPath(brush, path);
        using (var path = UiGeometry.RoundedPath(bounds, 24))
        using (var pen = new Pen(Color.FromArgb(64, 74, 155, 255), 1.3f))
            g.DrawPath(pen, path);

        // Soft glow behind the mark.
        var glowCentre = new PointF(Width / 2f, 132f);
        using (var glow = new GraphicsPath())
        {
            glow.AddEllipse(glowCentre.X - 120, glowCentre.Y - 62, 240, 124);
            using var glowBrush = new PathGradientBrush(glow)
            {
                CenterColor = Color.FromArgb(46, 74, 155, 255),
                SurroundColors = new[] { Color.FromArgb(0, 74, 155, 255) }
            };
            g.FillPath(glowBrush, glow);
        }

        // The pulse mark.
        var lift = 6f * (float)Math.Sin(phase);
        var pulse = new[]
        {
            new PointF(150f, 132f), new PointF(228f, 132f), new PointF(252f, 132f - 44f - lift),
            new PointF(286f, 132f + 46f + lift), new PointF(316f, 132f - 30f - lift), new PointF(338f, 132f),
            new PointF(450f, 132f)
        };
        using (var pen = new Pen(Color.FromArgb(74, 155, 255), 9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            var state = g.Save();
            g.TranslateTransform(0, 3);
            using var shadow = new Pen(Color.FromArgb(70, 20, 60, 140), 11f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(shadow, pulse);
            g.Restore(state);
            g.DrawLines(pen, pulse);
        }

        using (var titleFont = new Font("Segoe UI", 27, FontStyle.Bold))
        using (var titleBrush = new SolidBrush(Color.FromArgb(240, 246, 255)))
        using (var centred = new StringFormat { Alignment = StringAlignment.Center })
            g.DrawString("GameLagDoctor", titleFont, titleBrush, new RectangleF(0, 214, Width, 44), centred);

        // The tagline is the product name's own line and stays in English in both languages.
        using (var subFont = new Font("Segoe UI", 11.5f))
        using (var subBrush = new SolidBrush(Color.FromArgb(150, 168, 195)))
        using (var centred = new StringFormat { Alignment = StringAlignment.Center })
            g.DrawString("Know your PC. Make it faster.", subFont, subBrush, new RectangleF(0, 258, Width, 26), centred);

        var track = new Rectangle(120, 302, Width - 240, 5);
        using (var trackPath = UiGeometry.RoundedPath(track, 3))
        using (var trackBrush = new SolidBrush(Color.FromArgb(38, 52, 74)))
            g.FillPath(trackBrush, trackPath);
        var filled = new Rectangle(track.X, track.Y, Math.Max(6, (int)(track.Width * progress)), track.Height);
        using (var fillPath = UiGeometry.RoundedPath(filled, 3))
        using (var fillBrush = new LinearGradientBrush(filled, Color.FromArgb(96, 172, 255), Color.FromArgb(74, 100, 238), 0f))
            g.FillPath(fillBrush, fillPath);
    }
}
