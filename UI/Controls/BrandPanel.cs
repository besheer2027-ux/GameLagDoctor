using System.Drawing.Drawing2D;
using GameLagDoctor.Core;

namespace GameLagDoctor.UI;

/// <summary>The wordmark at the top of the sidebar.</summary>
internal sealed class BrandPanel : Control
{
    public BrandPanel() { DoubleBuffered = true; }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using var badge = new LinearGradientBrush(new Rectangle((Width - 54) / 2, 0, 54, 54), Color.FromArgb(63, 151, 255), Color.FromArgb(77, 100, 238), 35f);
        using var round = new GraphicsPath();
        round.AddRoundedRectangle(new Rectangle((Width - 54) / 2, 0, 54, 54), new Size(15, 15));
        e.Graphics.FillPath(badge, round);

        using var markFont = new Font("Segoe UI", 22, FontStyle.Bold);
        using var markBrush = new SolidBrush(Color.White);
        var markSize = e.Graphics.MeasureString("G", markFont);
        e.Graphics.DrawString("G", markFont, markBrush, (Width - markSize.Width) / 2, 7);

        using var wordFont = new Font("Segoe UI", 15, FontStyle.Bold);
        const string first = "GAME LAG";
        const string second = "DOCTOR";
        var firstSize = e.Graphics.MeasureString(first, wordFont);
        var secondSize = e.Graphics.MeasureString(second, wordFont);
        using var blue = new SolidBrush(Color.FromArgb(75, 176, 255));
        using var white = new SolidBrush(AppTheme.IsDark ? Color.White : Color.FromArgb(34, 46, 64));
        e.Graphics.DrawString(first, wordFont, blue, (Width - firstSize.Width) / 2, 58);
        e.Graphics.DrawString(second, wordFont, white, (Width - secondSize.Width) / 2, 82);

        using var subFont = new Font("Segoe UI", 8.5f);
        var caption = S.WindowsCareAndPerformance;
        var subSize = e.Graphics.MeasureString(caption, subFont);
        using var subBrush = new SolidBrush(AppTheme.IsDark ? Color.FromArgb(153, 169, 192) : Color.FromArgb(102, 117, 139));
        e.Graphics.DrawString(caption, subFont, subBrush, (Width - subSize.Width) / 2, 111);
    }
}
