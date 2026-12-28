using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using GameLagDoctor.Core;

namespace GameLagDoctor.UI;

/// <summary>One line of the overlay: a label and the number beside it.</summary>
public sealed record OverlayRow(string Label, string Value);

/// <summary>Everything the overlay draws at one moment. Nothing here is estimated: the caller
/// only fills a number in when the capture actually measured one.</summary>
public sealed record OverlayContent(
    string? Application,
    string Headline,
    string HeadlineLabel,
    IReadOnlyList<OverlayRow> Rows,
    string? Note)
{
    public static readonly OverlayContent Empty = new(null, "—", "FPS", Array.Empty<OverlayRow>(), null);
}

/// <summary>
/// The panel over the game: an always-on-top layered window that draws over windowed and
/// borderless full-screen games. It cannot draw over exclusive full-screen, where Windows hands
/// the display to the game alone, and the app says so in plain words rather than pretending.
/// It never hooks, injects into or reads the game's own memory - it draws the frame numbers the
/// app already measured from PresentMon's output.
/// </summary>
public sealed class OverlayForm : Form
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;
    private const int WmNchittest = 0x0084;
    private const int HtCaption = 2;
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;
    private const int ShowHideHotkeyId = 0x4744;
    private const int LockHotkeyId = 0x4745;

    private static readonly Color PanelColor = Color.FromArgb(9, 13, 20);
    private static readonly Color AccentColor = Color.FromArgb(86, 150, 255);
    private static readonly Color HeadlineColor = Color.FromArgb(246, 250, 255);
    private static readonly Color LabelColor = Color.FromArgb(158, 175, 198);
    private static readonly Color ValueColor = Color.FromArgb(226, 236, 249);

    private OverlayContent content = OverlayContent.Empty;
    private float scale = 1f;
    private bool locked = true;
    private bool built;
    private bool hotkeysRegistered;

    private Font? headlineFont, unitFont, rowLabelFont, rowValueFont, smallFont;
    private Rectangle appRect, headlineRect, unitRect, noteRect;
    private readonly List<Rectangle> rowLabelRects = new();
    private readonly List<Rectangle> rowValueRects = new();

    /// <summary>Raised when the show/hide hotkey is pressed.</summary>
    public event Action? ShowHideRequested;

    /// <summary>Raised when the lock hotkey is pressed.</summary>
    public event Action? LockToggleRequested;

    /// <summary>Raised after the panel has been dragged to a new place.</summary>
    public event Action<Point>? PositionChanged;

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = PanelColor;
        DoubleBuffered = true;
        Cursor = Cursors.SizeAll;
        Text = "GameLagDoctor overlay";
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        ClientSize = new Size(220, 120);
    }

    /// <summary>False when another program already owns one of the two hotkeys.</summary>
    public bool HotkeysRegistered => hotkeysRegistered;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            // Never take focus from the game, never appear as a taskbar window, and stay click-through
            // until he unlocks it to move it.
            parameters.ExStyle |= WsExToolWindow | WsExNoActivate;
            if (locked) parameters.ExStyle |= WsExTransparent;
            return parameters;
        }
    }

    /// <summary>Replaces what is drawn. Sizes the window to the text and repaints only if it changed.</summary>
    public void Render(OverlayContent next)
    {
        content = next;
        BuildFonts();
        var size = Measure();
        if (ClientSize != size) ClientSize = size;
        Invalidate();
    }

    public void ApplyScale(float value)
    {
        if (Math.Abs(value - scale) < 0.001f) return;
        scale = value;
        BuildFonts();
        var size = Measure();
        if (ClientSize != size) ClientSize = size;
        Invalidate();
    }

    /// <summary>Locked keeps every click going to the game; unlocked lets him drag the panel.</summary>
    public void SetLocked(bool value)
    {
        locked = value;
        Cursor = value ? Cursors.Default : Cursors.SizeAll;
        if (IsHandleCreated)
        {
            var style = GetWindowLong(Handle, GwlExStyle);
            var updated = value ? style | WsExTransparent : style & ~WsExTransparent;
            if (updated != style) SetWindowLong(Handle, GwlExStyle, updated);
        }
        Invalidate();
    }

    public void ApplyOpacity(int percent) => Opacity = Math.Clamp(percent, 25, 100) / 100.0;

    private void BuildFonts()
    {
        if (built && Math.Abs(fontScale - scale) < 0.001f) return;
        DisposeFonts();
        headlineFont = new Font("Segoe UI", 26f * scale, FontStyle.Bold);
        unitFont = new Font("Segoe UI", 10.5f * scale, FontStyle.Bold);
        rowLabelFont = new Font("Segoe UI", 9.5f * scale);
        rowValueFont = new Font("Segoe UI", 10.5f * scale, FontStyle.Bold);
        smallFont = new Font("Segoe UI", 8.5f * scale);
        fontScale = scale;
        built = true;
    }

    private float fontScale;

    private Size Measure()
    {
        if (headlineFont is null || unitFont is null || rowLabelFont is null || rowValueFont is null || smallFont is null)
            return new Size(220, 120);

        var pad = (int)Math.Round(13 * scale);
        var width = 0;
        var height = pad * 2;

        appRect = Rectangle.Empty;
        if (!string.IsNullOrWhiteSpace(content.Application))
        {
            var size = TextRenderer.MeasureText(content.Application, smallFont);
            appRect = new Rectangle(pad, height, size.Width, size.Height);
            width = Math.Max(width, size.Width);
            height += size.Height + (int)Math.Round(2 * scale);
        }

        headlineRect = Rectangle.Empty;
        unitRect = Rectangle.Empty;
        if (!string.IsNullOrWhiteSpace(content.Headline))
        {
            var number = TextRenderer.MeasureText(content.Headline, headlineFont);
            var unit = TextRenderer.MeasureText(content.HeadlineLabel, unitFont);
            var baseline = height + (number.Height - unit.Height) / 2;
            headlineRect = new Rectangle(pad, height, number.Width, number.Height);
            unitRect = new Rectangle(pad + number.Width + (int)Math.Round(8 * scale), baseline, unit.Width, unit.Height);
            width = Math.Max(width, number.Width + (int)Math.Round(8 * scale) + unit.Width);
            height += number.Height;
        }

        rowLabelRects.Clear();
        rowValueRects.Clear();
        if (content.Rows.Count > 0) height += (int)Math.Round(3 * scale);
        foreach (var row in content.Rows)
        {
            var label = TextRenderer.MeasureText(row.Label, rowLabelFont);
            var value = TextRenderer.MeasureText(row.Value, rowValueFont);
            var rowHeight = Math.Max(label.Height, value.Height);
            rowLabelRects.Add(new Rectangle(pad, height, label.Width, rowHeight));
            rowValueRects.Add(new Rectangle(pad, height, value.Width, rowHeight));
            width = Math.Max(width, label.Width + (int)Math.Round(22 * scale) + value.Width);
            height += rowHeight;
        }

        noteRect = Rectangle.Empty;
        if (!string.IsNullOrWhiteSpace(content.Note))
        {
            var note = TextRenderer.MeasureText(content.Note, smallFont);
            noteRect = new Rectangle(pad, height + (int)Math.Round(3 * scale), note.Width, note.Height);
            width = Math.Max(width, note.Width);
            height += note.Height + (int)Math.Round(3 * scale);
        }

        width += pad * 2;
        height += (int)Math.Round(2 * scale);
        return new Size(Math.Max(120, width), Math.Max(48, height));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using (var brush = new SolidBrush(PanelColor)) g.FillRectangle(brush, ClientRectangle);

        // The accent bar on the leading edge, and a visible outline only while it can be moved.
        using (var accent = new SolidBrush(AccentColor))
            g.FillRectangle(accent, new Rectangle(0, 0, Math.Max(2, (int)Math.Round(3 * scale)), ClientSize.Height));
        if (!locked)
            using (var pen = new Pen(AccentColor, 1f))
                g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);

        if (headlineFont is null || unitFont is null || rowLabelFont is null || rowValueFont is null || smallFont is null) return;

        if (appRect != Rectangle.Empty && content.Application is { } application)
            TextRenderer.DrawText(g, application, smallFont, appRect, LabelColor, TextFormatFlags.NoPadding);

        if (headlineRect != Rectangle.Empty)
        {
            TextRenderer.DrawText(g, content.Headline, headlineFont, headlineRect, HeadlineColor, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, content.HeadlineLabel, unitFont, unitRect, LabelColor, TextFormatFlags.NoPadding);
        }

        for (var index = 0; index < content.Rows.Count && index < rowLabelRects.Count; index++)
        {
            var row = content.Rows[index];
            TextRenderer.DrawText(g, row.Label, rowLabelFont, rowLabelRects[index], LabelColor, TextFormatFlags.NoPadding);
            // The value is right-aligned to the panel's inner edge so a changing digit count does not shift the label.
            var right = new Rectangle(ClientSize.Width - (int)Math.Round(13 * scale) - rowValueRects[index].Width, rowValueRects[index].Y, rowValueRects[index].Width, rowValueRects[index].Height);
            TextRenderer.DrawText(g, row.Value, rowValueFont, right, ValueColor, TextFormatFlags.NoPadding);
        }

        if (noteRect != Rectangle.Empty && content.Note is { } note)
            TextRenderer.DrawText(g, note, smallFont, noteRect, LabelColor, TextFormatFlags.NoPadding);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Opacity comes from the saved settings, applied by OverlayService; nothing is hard-coded here.
        var showHide = RegisterHotKey(Handle, ShowHideHotkeyId, ModControl | ModAlt | ModNoRepeat, (int)Keys.O);
        var lockToggle = RegisterHotKey(Handle, LockHotkeyId, ModControl | ModAlt | ModNoRepeat, (int)Keys.M);
        hotkeysRegistered = showHide && lockToggle;
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        try
        {
            UnregisterHotKey(Handle, ShowHideHotkeyId);
            UnregisterHotKey(Handle, LockHotkeyId);
        }
        catch { }
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WmHotkey)
        {
            switch (message.WParam.ToInt32())
            {
                case ShowHideHotkeyId: ShowHideRequested?.Invoke(); return;
                case LockHotkeyId: LockToggleRequested?.Invoke(); return;
            }
        }
        // Unlocked, the whole panel behaves like a window caption, so Windows itself drags it.
        if (message.Msg == WmNchittest && !locked)
        {
            message.Result = (IntPtr)HtCaption;
            return;
        }
        base.WndProc(ref message);
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        if (Visible) PositionChanged?.Invoke(Location);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) DisposeFonts();
        base.Dispose(disposing);
    }

    private void DisposeFonts()
    {
        headlineFont?.Dispose(); headlineFont = null;
        unitFont?.Dispose(); unitFont = null;
        rowLabelFont?.Dispose(); rowLabelFont = null;
        rowValueFont?.Dispose(); rowValueFont = null;
        smallFont?.Dispose(); smallFont = null;
        built = false;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr window, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, int key);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
