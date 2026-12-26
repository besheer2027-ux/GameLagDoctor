using System.Diagnostics;
using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameLagDoctor;

public sealed class MainForm : Form
{
    private static readonly Lazy<Image?> WhatsAppLogo = new(LoadWhatsAppLogo);
    private Color bg = Color.FromArgb(9, 13, 23), sideBg = Color.FromArgb(12, 18, 31), cardBg = Color.FromArgb(19, 27, 43);
    private Color accent = Color.FromArgb(86, 150, 255), text = Color.FromArgb(245, 249, 255), muted = Color.FromArgb(148, 165, 191);
    private readonly Color lightBg = Color.FromArgb(244, 247, 252), lightSide = Color.FromArgb(252, 253, 255), lightCard = Color.FromArgb(255, 255, 255);
    private Panel? pageHost; private Label? cpuNumber, ramNumber, pageHeading, pageSubheading, statusLabel;
    private string currentPage = "home"; private readonly System.Windows.Forms.Timer liveTimer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer motionTimer = new() { Interval = 16 }; private int motionFrame;
    private readonly System.Windows.Forms.Timer scanClock = new() { Interval = 1000 }; private Stopwatch? activeScanWatch; private Label? scanTimerLabel, scanStageLabel; private ProgressBar? scanProgressBar; private TimeSpan expectedScanDuration = TimeSpan.FromMinutes(20);
    private readonly WindowsPerformanceService performance = new();
    private readonly List<NavButton> navButtons = new();
    private readonly Dictionary<string, Control> pageCache = new();
    private readonly System.Windows.Forms.Timer uiTimer = new() { Interval = 60 }; private float uiPhase;
    private bool Dark => AppTheme.IsDark;
    private void ApplyPalette()
    {
        if (AppTheme.Mode == AppTheme.ThemeMode.Comfort)
        {
            bg = Color.FromArgb(26, 23, 20); sideBg = Color.FromArgb(32, 28, 23); cardBg = Color.FromArgb(41, 36, 29);
            accent = Color.FromArgb(236, 176, 104); text = Color.FromArgb(240, 234, 223); muted = Color.FromArgb(176, 162, 142);
        }
        else
        {
            bg = Color.FromArgb(9, 13, 23); sideBg = Color.FromArgb(12, 18, 31); cardBg = Color.FromArgb(19, 27, 43);
            accent = Color.FromArgb(86, 150, 255); text = Color.FromArgb(245, 249, 255); muted = Color.FromArgb(148, 165, 191);
        }
    }
    private Color Background => Dark ? bg : lightBg;
    private Color SidebarColor => Dark ? sideBg : lightSide;
    private Color CardColor => Dark ? cardBg : lightCard;
    private Color MainText => Dark ? text : Color.FromArgb(34, 46, 64);
    private Color SecondaryText => Dark ? muted : Color.FromArgb(102, 117, 139);

    public MainForm()
    {
        Text = "GameLagDoctor"; MinimumSize = new Size(1080, 720); Size = new Size(1440, 900);
        if (LoadAppIcon() is { } appIcon) Icon = appIcon;
        StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 10.5f); DoubleBuffered = true; AutoScaleMode = AutoScaleMode.Dpi;
        // Recover any temporary changes left behind by a crash or forced shutdown.
        performance.RestorePending();
        NetworkTuning.RestorePending();
        RenderShell();
        Shown += (_, _) => { ResizeCurrentPage(); var warm = new System.Windows.Forms.Timer { Interval = 900 }; warm.Tick += (_, _) => { warm.Stop(); warm.Dispose(); PrebuildPages(); }; warm.Start(); };
        liveTimer.Tick += (_, _) => { RefreshLiveStats(); try { if (performance.CheckTargetExited()) SetStatus(L("Game closed. CPU priority and power plan were restored.", "اللعبة قفلت؛ رجّعت أولوية المعالج وخطة الطاقة.")); } catch { } }; liveTimer.Start();
        uiTimer.Tick += (_, _) => TickUi(); uiTimer.Start();
        motionTimer.Tick += (_, _) => AnimatePage();
        scanClock.Tick += (_, _) => UpdateScanClock();
        FormClosing += (_, _) => { liveTimer.Stop(); motionTimer.Stop(); scanClock.Stop(); uiTimer.Stop(); liveTimer.Dispose(); motionTimer.Dispose(); scanClock.Dispose(); uiTimer.Dispose(); performance.Restore(); };
    }

    private string L(string en, string ar) => AppLanguage.T(en, ar);

    private void RenderShell()
    {
        ApplyPalette();
        SuspendLayout(); Controls.Clear(); navButtons.Clear(); pageCache.Clear(); BackColor = Background; ForeColor = MainText;
        var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Background, Padding = new Padding(0) };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 272)); frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(frame);
        frame.Controls.Add(BuildSidebar(), 0, 0);
        var main = new GradientPanel { Dock = DockStyle.Fill, BackColor = Background, TopColor = Background, BottomColor = ControlPaint.Dark(Background, 0.10f), Padding = new Padding(38, 28, 38, 30) };
        frame.Controls.Add(main, 1, 0);
        var header = BuildHeader(); header.Dock = DockStyle.Top; header.Height = 96;
        pageHost = new GradientPanel { Dock = DockStyle.Fill, BackColor = Background, TopColor = Background, BottomColor = ControlPaint.Dark(Background, 0.10f), AutoScroll = true, Padding = new Padding(0, 4, 8, 18) };
        pageHost.Resize += (_, _) => ResizeCurrentPage();
        main.Controls.Add(pageHost); main.Controls.Add(header);
        ShowPage(currentPage, animate: false);
        ResumeLayout(true);
    }

    private Control BuildSidebar()
    {
        var side = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = SidebarColor, Padding = new Padding(20, 26, 20, 20), ColumnCount = 1, RowCount = 3 };
        side.RowStyles.Add(new RowStyle(SizeType.Absolute, 132)); side.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); side.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        side.Controls.Add(new BrandPanel { Dock = DockStyle.Fill, BackColor = SidebarColor }, 0, 0);
        var nav = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = false, BackColor = SidebarColor, Padding = new Padding(0, 20, 0, 0) };
        AddNav(nav, NavGlyph.Home, L("Overview", "نظرة عامة"), "home");
        AddNav(nav, NavGlyph.Device, L("Device details", "معلومات الجهاز"), "device");
        AddNav(nav, NavGlyph.Diagnostics, L("Diagnostics", "فحص المشاكل"), "diagnostics");
        AddNav(nav, NavGlyph.Boost, L("Game performance", "أداء الألعاب"), "boost");
        AddNav(nav, NavGlyph.Network, L("Network", "الشبكة"), "network");
        AddNav(nav, NavGlyph.Assistant, L("AI assistant", "المساعد الذكي"), "ai");
        AddNav(nav, NavGlyph.Security, L("Security", "الحماية"), "security");
        side.Controls.Add(nav, 0, 1);
        var contact = new Button { Dock = DockStyle.Fill, Text = string.Empty, FlatStyle = FlatStyle.Flat, BackColor = Dark ? Color.FromArgb(13, 112, 87) : Color.FromArgb(18, 125, 94), ForeColor = Color.White, Font = new Font("Segoe UI", 11, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0), AccessibleName = "Open WhatsApp chat with bisho_cs" };
        contact.FlatAppearance.BorderSize = 0; contact.FlatAppearance.MouseOverBackColor = Color.FromArgb(18, 135, 102); contact.SizeChanged += (_, _) => ApplyRoundedRegion(contact, 12); contact.Paint += (_, e) => PaintWhatsApp(contact, e.Graphics); contact.Click += (_, _) => OpenWhatsAppChat();
        side.Controls.Add(contact, 0, 2); return side;
    }

    private void AddNav(FlowLayoutPanel nav, NavGlyph icon, string title, string page)
    {
        var item = new NavButton
        {
            Text = title, Icon = icon, Width = 232, Height = 58, Margin = new Padding(0, 0, 0, 9),
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            BaseBack = SidebarColor, HoverBack = CardColor, IdleText = SecondaryText, ActiveText = MainText,
            Accent = accent, BarOnRight = !AppLanguage.IsEnglish, Cursor = Cursors.Hand, TabStop = false
        };
        item.Click += (_, _) => ShowPage(page);
        nav.Controls.Add(item); navButtons.Add(item);
    }

    private void AnimatedRebuild(Action rebuild)
    {
        var fadeOut = new System.Windows.Forms.Timer { Interval = 14 };
        var step = 0;
        fadeOut.Tick += (_, _) =>
        {
            step++;
            try { Opacity = Math.Max(0.2, 1.0 - step / 5.0); } catch { }
            if (step < 5) return;
            fadeOut.Stop(); fadeOut.Dispose();
            try { rebuild(); } catch { }
            var fadeIn = new System.Windows.Forms.Timer { Interval = 14 };
            var back = 0;
            fadeIn.Tick += (_, _) =>
            {
                back++;
                try { Opacity = Math.Min(1.0, 0.2 + back / 5.0); } catch { }
                if (back < 5) return;
                fadeIn.Stop(); fadeIn.Dispose();
                try { Opacity = 1.0; } catch { }
            };
            fadeIn.Start();
        };
        fadeOut.Start();
    }

    private void TickUi()
    {
        uiPhase += 0.14f;
        if (uiPhase > 628f) uiPhase -= 628f;
        foreach (var item in navButtons) item.Tick(uiPhase);
    }

    private Control BuildHeader()
    {
        var header = new Panel { BackColor = Background };
        pageHeading = new Label { AutoSize = true, Location = new Point(0, 3), Font = new Font("Segoe UI", 30, FontStyle.Bold), ForeColor = MainText, Text = "" };
        pageSubheading = new Label { AutoSize = true, Location = new Point(2, 63), Font = new Font("Segoe UI", 12), ForeColor = SecondaryText, Text = "" };
        statusLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Font = new Font("Segoe UI", 10), ForeColor = SecondaryText, TextAlign = ContentAlignment.MiddleRight };
        switchMeter = new Label { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Font = new Font("Segoe UI", 8.5f), ForeColor = SecondaryText, Text = "" };
        header.Controls.Add(switchMeter);
        var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Background, Padding = new Padding(0), Margin = new Padding(0) };
        var lang = ToolbarButton(AppLanguage.IsEnglish ? "عربي مصري" : "English"); lang.Click += (_, _) => AnimatedRebuild(() => { AppLanguage.Toggle(); RenderShell(); });
        var theme = ToolbarButton(AppTheme.Mode switch
        {
            AppTheme.ThemeMode.Dark => "☀  " + L("Light", "فاتح"),
            AppTheme.ThemeMode.Light => "◐  " + L("Comfort", "مريح للعين"),
            _ => "☾  " + L("Dark", "داكن")
        });
        theme.Click += (_, _) => AnimatedRebuild(() => { AppTheme.Cycle(); RenderShell(); });
        actions.Controls.Add(lang); actions.Controls.Add(theme);
        header.Controls.Add(pageHeading); header.Controls.Add(pageSubheading); header.Controls.Add(statusLabel); header.Controls.Add(actions);
        header.Paint += (_, e) => { using var pen = new Pen(Dark ? Color.FromArgb(34, 47, 67) : Color.FromArgb(222, 230, 240)); e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1); };
        header.Resize += (_, _) => { actions.Location = new Point(Math.Max(0, header.ClientSize.Width - actions.Width), 8); statusLabel.Location = new Point(Math.Max(0, header.ClientSize.Width - actions.Width - statusLabel.Width - 18), 60); if (switchMeter != null) switchMeter.Location = new Point(Math.Max(0, header.ClientSize.Width - switchMeter.Width - 2), 80); };
        return header;
    }

    private Button ToolbarButton(string title)
    {
        var b = new Button { Text = title, AutoSize = true, Height = 42, MinimumSize = new Size(98, 42), FlatStyle = FlatStyle.Flat, BackColor = CardColor, ForeColor = MainText, Font = new Font("Segoe UI", 10, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(7, 0, 0, 0), Padding = new Padding(12, 0, 12, 0) };
        b.FlatAppearance.BorderColor = Dark ? Color.FromArgb(50, 65, 88) : Color.FromArgb(222, 229, 239); b.FlatAppearance.MouseOverBackColor = Dark ? Color.FromArgb(30, 44, 66) : Color.FromArgb(236, 242, 251); b.SizeChanged += (_, _) => ApplyRoundedRegion(b, 9); return b;
    }

    private void ShowPage(string page, bool animate = true)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        currentPage = page; if (pageHost is null) return;
        pageHost.SuspendLayout(); pageHost.BackColor = Background;
        for (var i = 0; i < navButtons.Count; i++)
        {
            navButtons[i].Active = i == Array.IndexOf(new[] { "home", "device", "diagnostics", "boost", "network", "ai", "security" }, page);
            navButtons[i].Invalidate();
        }
        var title = page switch { "device" => L("Device details", "معلومات الجهاز"), "diagnostics" => L("System diagnostics", "فحص الكمبيوتر"), "boost" => L("Game performance", "أداء الألعاب"), "network" => L("Network", "الشبكة"), "ai" => L("AI assistant", "المساعد الذكي"), "security" => L("Security center", "مركز الحماية"), _ => L("Performance overview", "نظرة عامة على الأداء") };
        if (pageHeading != null) pageHeading.Text = title;
        if (pageSubheading != null) pageSubheading.Text = page switch {
            "device" => L("Hardware and Windows details", "تفاصيل مكونات الجهاز وويندوز"),
            "diagnostics" => L("Review system health and Windows checks", "راجع حالة الجهاز وفحوصات ويندوز"),
            "boost" => L("Choose practical, reversible performance settings", "اختار إعدادات أداء عملية وتقدر ترجعها"),
            "network" => L("Measure your connection and steady it for the session", "قيس اتصالك وثبّته وقت الجلسة"),
            "ai" => L("Explains your results and what to do next", "يشرحلك النتايج ويقولك تعمل إيه"),
            "security" => L("Run a scan with Microsoft Defender", "افحص الجهاز باستخدام Microsoft Defender"),
            _ => L("Live system status and useful actions", "متابعة مباشرة للجهاز وأدوات مفيدة") };
        Control body;
        if (!pageCache.TryGetValue(page, out var existing) || existing.IsDisposed)
        {
            body = PageFlow();
            body.SuspendLayout();
            switch (page) { case "device": BuildDevice((FlowLayoutPanel)body); break; case "diagnostics": BuildDiagnostics((FlowLayoutPanel)body); break; case "boost": BuildBoost((FlowLayoutPanel)body); break; case "network": BuildNetwork((FlowLayoutPanel)body); break; case "ai": BuildAssistant((FlowLayoutPanel)body); break; case "security": BuildSecurity((FlowLayoutPanel)body); break; default: BuildHome((FlowLayoutPanel)body); break; }
            body.ResumeLayout(false);
            pageCache[page] = body;
            body.Visible = false;
            pageHost.Controls.Add(body);
        }
        else body = existing;
        // Pages stay parented once built; switching only toggles visibility, so no re-layout of the page tree.
        foreach (Control other in pageHost.Controls) if (!ReferenceEquals(other, body) && other.Visible) other.Visible = false;
        body.Location = new Point(0, 0);
        body.Visible = true;
        body.BringToFront();
        pageHost.ResumeLayout(true); ResizeCurrentPage();
        clock.Stop(); if (switchMeter is { IsDisposed: false }) switchMeter.Text = "\u062A\u0646\u0642\u0644 " + clock.ElapsedMilliseconds + " ms";
        if (page == "network") try { networkStateRefresh?.Invoke(); } catch { }
    }

    private FlowLayoutPanel PageFlow() => new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowOnly, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Background, Margin = new Padding(0), Padding = new Padding(0), Width = Math.Max(520, (pageHost?.ClientSize.Width ?? 920) - 24), RightToLeft = RightToLeft.No };
    private void AnimatePage() { if (pageHost is null || pageHost.Controls.Count == 0) { motionTimer.Stop(); return; } motionFrame++; var t = Math.Min(1d, motionFrame / 9d); var eased = 1d - Math.Pow(1d - t, 3); var p = pageHost.Controls[0]; p.Location = new Point(0, (int)Math.Round(14 * (1d - eased))); if (motionFrame >= 9) motionTimer.Stop(); }

    private bool resizingPage; private Label? switchMeter;
    private Label? networkStateLabel; private Button? networkToggle; private Action? networkStateRefresh;
    private void ResizeCurrentPage()
    {
        if (resizingPage || pageHost is null) return;
        FlowLayoutPanel? flow = null;
        foreach (Control c in pageHost.Controls) if (c.Visible && c is FlowLayoutPanel f) { flow = f; break; }
        if (flow is null) return;
        var width = Math.Max(520, pageHost.ClientSize.Width - 24);
        if (flow.MinimumSize.Width == width) return;
        resizingPage = true;
        try
        {
            flow.SuspendLayout();
            flow.MinimumSize = new Size(width, 0); flow.Width = width;
            foreach (Control c in flow.Controls)
            {
                if (c is TableLayoutPanel) { if (c.Width != width - 10) { c.MinimumSize = new Size(width - 10, 0); c.Width = width - 10; } }
                else if (c is TextBox) { if (c.Width != width - 10) c.Width = width - 10; }
            }
            flow.ResumeLayout();
        }
        finally { resizingPage = false; }
    }

    private void DiscardPage(string page)
    {
        if (pageHost is null || !pageCache.TryGetValue(page, out var control)) return;
        pageCache.Remove(page);
        pageHost.Controls.Remove(control);
        control.Dispose();
    }

    private void PrebuildPages()
    {
        var queue = new Queue<string>(new[] { "device", "diagnostics", "boost", "network", "ai", "security" });
        var builder = new System.Windows.Forms.Timer { Interval = 250 };
        builder.Tick += (_, _) =>
        {
            if (queue.Count == 0) { builder.Stop(); builder.Dispose(); return; }
            var page = queue.Dequeue();
            if (pageCache.ContainsKey(page)) return;
            try
            {
                var flow = PageFlow();
                flow.SuspendLayout();
                switch (page) { case "device": BuildDevice(flow); break; case "diagnostics": BuildDiagnostics(flow); break; case "boost": BuildBoost(flow); break; case "network": BuildNetwork(flow); break; case "ai": BuildAssistant(flow); break; default: BuildSecurity(flow); break; }
                flow.ResumeLayout(false);
                flow.Visible = false;
                pageHost?.Controls.Add(flow);
                pageCache[page] = flow;
            }
            catch { }
        };
        builder.Start();
    }

    private void BuildHome(FlowLayoutPanel body)
    {
        var cards = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowOnly, Width = Math.Max(690, (pageHost?.ClientSize.Width ?? 920) - 38), ColumnCount = 3, RowCount = 1, BackColor = Background, Margin = new Padding(0, 0, 0, 18), Padding = new Padding(0) };
        for (int i = 0; i < 3; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        cpuNumber = new Label { Text = "—", Font = new Font("Segoe UI", 32, FontStyle.Bold), ForeColor = accent, AutoSize = true };
        ramNumber = new Label { Text = "—", Font = new Font("Segoe UI", 32, FontStyle.Bold), ForeColor = accent, AutoSize = true };
        cards.Controls.Add(Metric(L("CPU load", "استخدام المعالج"), cpuNumber, L("Live processor usage", "قراءة مباشرة للمعالج"), "◉"), 0, 0);
        cards.Controls.Add(Metric(L("Memory", "استخدام الرام"), ramNumber, L("RAM currently in use", "نسبة الرام المستخدمة"), "▤"), 1, 0);
        cards.Controls.Add(Metric(L("System", "النظام"), new Label { Text = Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit", Font = new Font("Segoe UI", 28, FontStyle.Bold), ForeColor = accent, AutoSize = true }, $"{Environment.ProcessorCount} {L("logical processors", "معالج منطقي")}", "▣"), 2, 0);
        body.Controls.Add(cards);
        var overview = Card(L("Your device at a glance", "ملخص سريع عن جهازك"));
        AddParagraph(overview, L("GameLagDoctor brings system information, health checks, security scans, and practical game settings together in one place.", "GameLagDoctor بيجمع معلومات الجهاز وفحوصات ويندوز والحماية وإعدادات الألعاب في مكان واحد."));
        var actions = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 8, 0, 0) };
        actions.Controls.Add(Action(L("View device details", "شوف مواصفات الجهاز"), () => ShowPage("device")));
        actions.Controls.Add(Action(L("Run diagnostics", "ابدأ فحص المشاكل"), () => ShowPage("diagnostics")));
        actions.Controls.Add(Action(L("Gaming settings", "إعدادات الألعاب"), () => ShowPage("boost")));
        AddContent(overview, actions); body.Controls.Add(overview);
        var info = Card(L("About performance limits", "معلومة عن حدود الأداء"));
        AddParagraph(info, L("Windows power and GPU preferences can help a selected app use available resources. They do not overclock hardware or bypass cooling and voltage limits.", "إعدادات الطاقة وكرت الشاشة ممكن تساعد برنامج يستخدم موارد الجهاز المتاحة، لكنها مش كسر سرعة ومش بتلغي حدود التبريد أو الفولت.")); body.Controls.Add(info);
    }

    private void BuildDevice(FlowLayoutPanel body)
    {
        var report = Report(L("Reading device information…", "جاري قراءة معلومات الجهاز…"));
        var card = Card(L("Hardware and Windows inventory", "مكونات الجهاز وويندوز"));
        AddParagraph(card, L("This report reads the hardware and Windows details available on this computer. Some manufacturers do not expose every sensor or device field.", "التقرير بيعرض معلومات مكونات الجهاز وويندوز اللي الكمبيوتر بيسمح بقراءتها. بعض الشركات مش بتعرض كل بيانات القطع أو الحساسات."));
        AddContent(card, report); body.Controls.Add(card); _ = LoadReport(report, SystemInspector.GetDeviceReport);
    }

    private void BuildDiagnostics(FlowLayoutPanel body)
    {
        var card = Card(L("Windows health checks", "فحوصات حالة ويندوز"));
        AddParagraph(card, L("The quick scan checks drive space, running apps, device status and startup entries, then gives you a short list of what needs attention. The Windows file check (SFC and DISM) is separate because it can take 10 to 20 minutes.", "الفحص السريع بيشوف مساحة الأقراص والبرامج الشغالة وحالة الأجهزة وبرامج بدء التشغيل، وبعدها بيديك لستة قصيرة باللي محتاج انتباهك. فحص ملفات ويندوز (SFC وDISM) منفصل لأنه ممكن ياخد من 10 لـ 20 دقيقة."));
        var report = Report(L("Select Start scan to generate a report.", "اضغط ابدأ الفحص عشان يظهر التقرير."));
        var scanInfo = new Panel { Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 900) - 90), Height = 96, BackColor = Dark ? Color.FromArgb(17, 27, 43) : Color.FromArgb(244, 248, 253), Margin = new Padding(0, 8, 0, 8), Padding = new Padding(15), Visible = false };
        scanTimerLabel = new Label { Dock = DockStyle.Top, Height = 26, ForeColor = MainText, Font = new Font("Segoe UI", 11, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        scanStageLabel = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = SecondaryText, Font = new Font("Segoe UI", 9.5f), TextAlign = ContentAlignment.MiddleLeft };
        scanProgressBar = new ProgressBar { Dock = DockStyle.Bottom, Height = 7, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 24, Visible = false };
        scanInfo.Controls.Add(scanTimerLabel); scanInfo.Controls.Add(scanProgressBar); scanInfo.Controls.Add(scanStageLabel);

        Button quick = null!, deep = null!;
        var quickDone = false;
        var progress = new Progress<string>(stage => { if (!IsDisposed && scanStageLabel is { IsDisposed: false }) scanStageLabel.Text = stage; });

        async Task RunAsync(Button button, Func<string> work, string runningLabel, bool isDeep)
        {
            quick.Enabled = false; deep.Enabled = false; button.Text = runningLabel; UseWaitCursor = true;
            expectedScanDuration = isDeep ? TimeSpan.FromMinutes(15) : TimeSpan.FromSeconds(8);
            activeScanWatch = Stopwatch.StartNew();
            scanInfo.Visible = true; scanProgressBar.Visible = true; scanStageLabel.Text = L("Preparing Windows checks…", "جاري تجهيز فحوصات ويندوز…"); UpdateScanClock(); scanClock.Start();
            SetStatus(L("Scanning Windows…", "جاري فحص ويندوز…"));
            try
            {
                var result = AppLanguage.Localize(await Task.Run(work));
                activeScanWatch.Stop();
                if (isDeep) report.Text = quickDone && report.Text.Trim().Length > 0 ? report.Text.TrimEnd() + Environment.NewLine + Environment.NewLine + result : result;
                else { report.Text = result; quickDone = true; SavePreviousScanDuration(activeScanWatch.Elapsed); }
                scanStageLabel.Text = L("Scan completed", "الفحص خلص"); SetStatus(L("Scan finished", "الفحص خلص"));
            }
            catch (Exception ex)
            {
                report.Text = L("Unable to complete the scan:\r\n", "مش قادر أكمل الفحص:\r\n") + ex.Message;
                scanStageLabel.Text = L("Scan ended with an error", "الفحص وقف بسبب خطأ"); SetStatus(L("Scan failed", "الفحص ماكملش"));
            }
            finally
            {
                scanClock.Stop(); scanProgressBar.Visible = false; UseWaitCursor = false;
                if (!quick.IsDisposed) { quick.Enabled = true; quick.Text = L("Quick scan", "فحص سريع"); }
                if (!deep.IsDisposed) { deep.Enabled = true; deep.Text = L("Windows file check (slow)", "فحص ملفات ويندوز (بطيء)"); }
            }
        }

        quick = Action(L("Quick scan", "فحص سريع"), async () => await RunAsync(quick, () => SystemInspector.ScanQuick(progress), L("Scanning…", "جاري الفحص…"), false));
        deep = SecondaryAction(L("Windows file check (slow)", "فحص ملفات ويندوز (بطيء)"), async () => await RunAsync(deep, () => SystemInspector.ScanDeep(progress), L("Checking files…", "جاري فحص الملفات…"), true));
        AddContent(card, quick); AddContent(card, deep); AddContent(card, scanInfo); body.Controls.Add(card); body.Controls.Add(report);
    }

    private void UpdateScanClock()
    {
        if (activeScanWatch is null || scanTimerLabel is null || scanTimerLabel.IsDisposed) return;
        var elapsed = activeScanWatch.Elapsed; var remaining = expectedScanDuration - elapsed;
        scanTimerLabel.Text = remaining > TimeSpan.Zero
            ? L($"Estimated time remaining: {FormatClock(remaining)}   ·   Elapsed: {FormatClock(elapsed)}", $"الوقت المتبقي (تقديري): {FormatClock(remaining)}   ·   الوقت اللي عدى: {FormatClock(elapsed)}")
            : L($"Estimate passed · Still scanning · Elapsed: {FormatClock(elapsed)}", $"الوقت المتوقع عدى، والفحص لسه شغال · الوقت اللي عدى: {FormatClock(elapsed)}");
    }
    private static string FormatClock(TimeSpan time) => time.TotalHours >= 1 ? $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes:00}:{time.Seconds:00}";
    private static TimeSpan ReadPreviousScanDuration()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\GameLagDoctor\Diagnostics"); var seconds = Convert.ToDouble(k?.GetValue("LastScanSeconds", 0)); if (seconds is >= 60 and <= 5400) return TimeSpan.FromSeconds(seconds); } catch { }
        return TimeSpan.FromMinutes(20);
    }
    private static void SavePreviousScanDuration(TimeSpan duration)
    {
        try { using var k = Registry.CurrentUser.CreateSubKey(@"Software\GameLagDoctor\Diagnostics"); k?.SetValue("LastScanSeconds", Math.Clamp(duration.TotalSeconds, 60, 5400)); } catch { }
    }

    private void BuildBoost(FlowLayoutPanel body)
    {
        var oc = Card(L("Device-specific tuning check", "فحص التوافق مع كسر السرعة"));
        AddParagraph(oc, L("Device detection runs automatically when this page opens. Clock overclocking is only enabled when the exact CPU/GPU, driver, and vendor control API support applying and restoring settings. Detection alone does not change hardware.", "التعرّف على الجهاز بيشتغل تلقائي أول ما تفتح الصفحة. كسر السرعة مش هيتفعّل إلا لما موديل القطعة والتعريف وواجهة الشركة يدعموا التغيير والاسترجاع. الفحص لوحده مش بيغيّر إعدادات العتاد."));
        var compatibility = Report(L("Detecting CPU, graphics adapters, platform, and tuning support…", "جاري التعرّف على المعالج وكروت الشاشة والمنصة ودعم كسر السرعة…"), 280);
        Button check = null!; check = SecondaryAction(L("Check again", "افحص تاني"), async () => { check.Enabled = false; try { await LoadReport(compatibility, SystemInspector.GetTuningCompatibilityReport); } finally { if (!check.IsDisposed) check.Enabled = true; } });
        AddContent(oc, check); AddContent(oc, compatibility); AddContent(oc, SecondaryAction(L("View full hardware report", "اعرض تقرير الجهاز بالكامل"), () => ShowPage("device"))); body.Controls.Add(oc);
        _ = LoadReport(compatibility, SystemInspector.GetTuningCompatibilityReport);

        var cores = Card(L("CPU cores", "أنوية المعالج"));
        AddParagraph(cores, L("Windows runs all cores on its own and parks the ones it is not using. You can limit how many cores Windows uses, or stop the parking so every core stays ready. Changing the core count needs a restart to take effect, and Stop restores your original setting.", "ويندوز بيشغّل كل الأنوية أوتوماتيك وبيوقف اللي مش مستخدم منها. تقدر تحدّد عدد الأنوية اللي ويندوز يستخدمها، أو توقف الإيقاف المؤقت عشان كل الأنوية تفضل جاهزة. تغيير عدد الأنوية محتاج ريستارت عشان يتطبق، وزر الإيقاف بيرجّع إعدادك الأصلي."));
        var corePicker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, Font = new Font("Segoe UI", 11), Margin = new Padding(0, 8, 12, 8) };
        corePicker.Items.Add(L("All cores (Windows default)", "كل الأنوية (الافتراضي)"));
        for (var core = 2; core < Environment.ProcessorCount; core++) corePicker.Items.Add(string.Format(L("{0} cores", "{0} أنوية"), core));
        corePicker.SelectedIndex = 0;
        var coreState = new Label { AutoSize = true, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 6, 0, 6) };
        var currentLimit = WindowsPerformanceService.CurrentCoreLimit();
        coreState.Text = currentLimit is int limited
            ? string.Format(L("Windows is currently limited to {0} of {1} cores.", "ويندوز دلوقتي محدود على {0} من {1} أنوية."), limited, Environment.ProcessorCount)
            : string.Format(L("Windows is using all {0} cores right now.", "ويندوز بيستخدم كل الأنوية ({0}) دلوقتي."), Environment.ProcessorCount);
        if (currentLimit is int preset) { var index = preset - 1; if (index >= 0 && index < corePicker.Items.Count) corePicker.SelectedIndex = index; }
        var coreRow = ButtonRow();
        var coreApply = Action(L("Apply core setting", "طبّق إعداد الأنوية"), () =>
        {
            try
            {
                int? wanted = corePicker.SelectedIndex <= 0 ? null : corePicker.SelectedIndex + 1;
                performance.SetCoreLimit(wanted);
                coreState.Text = wanted is int limited
                    ? string.Format(L("Windows will use {0} of {1} cores after the next restart.", "ويندوز هيستخدم {0} من {1} أنوية بعد الريستارت الجاي."), limited, Environment.ProcessorCount)
                    : string.Format(L("Windows will go back to all {0} cores after the next restart.", "ويندوز هيرجع يستخدم كل الأنوية ({0}) بعد الريستارت الجاي."), Environment.ProcessorCount);
                MessageBox.Show(L("Saved. Restart Windows for the change to take effect. Stop restores your original setting, and that also needs a restart.", "اتحفظ. اعمل ريستارت لويندوز عشان التغيير يتطبق. زر الإيقاف بيرجّع إعدادك الأصلي، وكمان محتاج ريستارت."), "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { Error(L("Could not change the core setting.\r\n", "مش قادر أغيّر إعداد الأنوية.\r\n") + ex.Message); }
        });
        coreRow.Controls.Add(coreApply); coreRow.Controls.Add(corePicker);
        var stayReady = new CheckBox { Text = L("Keep every core ready while I play (no restart needed)", "خلي كل الأنوية جاهزة وقت اللعب (من غير ريستارت)"), AutoSize = true, ForeColor = MainText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 8, 0, 8) };
        stayReady.CheckedChanged += (_, _) => { try { if (stayReady.Checked) performance.ApplyCpuScheduling(); else performance.RestoreCpuSchedulingNow(); SetStatus(stayReady.Checked ? L("Cores are kept ready; Stop restores it.", "الأنوية بقت جاهزة؛ زر الإيقاف بيرجّعها.") : L("Core parking returned to the Windows default.", "الإيقاف المؤقت للأنوية رجع لافتراضي ويندوز.")); } catch (Exception ex) { Error(ex.Message); } };
        AddContent(cores, coreRow); AddContent(cores, stayReady); AddContent(cores, coreState);
        body.Controls.Add(cores);

        var proc = Card(L("Temporary game performance session", "جلسة أداء مؤقتة للعبة"));
        AddParagraph(proc, L("Select a running game or app. Start applies Windows High Performance and raises that process to High CPU scheduling priority right away. Stop restores the prior settings; the session also restores them when the selected app exits or GameLagDoctor closes.", "اختار لعبة أو برنامج شغال. تشغيل الجلسة بيحوّل ويندوز لأعلى أداء ويدي للعملية أولوية معالج High فورًا. الإيقاف بيرجّع الإعدادات القديمة، وكمان بترجع لما اللعبة تقفل أو تقفل GameLagDoctor."));
        AddParagraph(proc, L("This does not change CPU/GPU clock or voltage and cannot promise extra FPS. It removes Windows power-plan and scheduling limits where they apply. Keep the app open during the session.", "الجلسة دي مش بتغيّر تردد أو فولت المعالج وكرت الشاشة ومش ضمان لزيادة FPS. هي بتشيل قيود خطة الطاقة وجدولة ويندوز لما تكون مؤثرة. سيب التطبيق مفتوح طول الجلسة."));
        AddParagraph(proc, L("Only visible user applications are listed below. Select the game or app to boost, and check any other apps you want to close gracefully before starting the session. Windows services and protected system processes are never offered for closing.", "القائمة دي بتعرض برامج المستخدم المفتوحة والظاهرة فقط. اختار اللعبة أو البرنامج اللي عايز ترفع أداءه، واعمل علامة على البرامج الأخرى اللي عايز تقفلها بشكل آمن قبل بدء الجلسة. خدمات ويندوز والعمليات المحمية مش هتظهر للإغلاق."));
        var list = new ListView { Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 900) - 90), Height = 230, View = View.Details, CheckBoxes = true, FullRowSelect = true, GridLines = true, HideSelection = false, MultiSelect = false, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 10), BackColor = Dark ? Color.FromArgb(14, 22, 36) : Color.White, ForeColor = MainText, Margin = new Padding(4, 8, 10, 4) };
        list.Columns.Add(L("Running application", "البرنامج الشغال"), 270);
        list.Columns.Add(L("Memory", "الذاكرة"), 110);
        list.Columns.Add(L("Process ID", "رقم العملية"), 100);
        list.Columns.Add(L("Path", "المسار"), 420);
        var row = ButtonRow();
        row.Controls.Add(SecondaryAction(L("Refresh apps", "حدّث البرامج"), () => RefreshProcessList(list)));
        row.Controls.Add(SecondaryAction(L("Close checked apps", "اقفل البرامج المحددة"), () => CloseCheckedApps(list)));
        row.Controls.Add(Action(L("Start performance session", "ابدأ جلسة الأداء"), () => StartGameSession(list)));
        row.Controls.Add(SecondaryAction(L("Stop and restore", "أوقف ورجّع الإعدادات"), StopGameSession));
        AddContent(proc, list); AddContent(proc, row); body.Controls.Add(proc); RefreshProcessList(list);

    }

    private void BuildAssistant(FlowLayoutPanel body)
    {
        if (!AiAdvisor.HasKey)
        {
            var setup = Card(L("Connect the AI assistant", "اربط المساعد الذكي"));
            AddParagraph(setup, L(
                "The assistant explains your reports and turns them into ordered, concrete steps. It runs on your own free Google key and talks to Google directly from this PC: there is no server in between, nothing is collected, and only the device report you can preview is sent.",
                "المساعد بيشرحلك التقارير ويحوّلها لخطوات مرتبة ومحددة. بيشتغل بمفتاحك المجاني من جوجل، وبيكلّم جوجل مباشرة من الجهاز: مفيش سيرفر في النص، مفيش جمع بيانات، واللي بيتبعت هو تقرير الجهاز اللي تقدر تشوفه قبل الإرسال."));
            AddParagraph(setup, L(
                "How to get the key, five steps:\n1. Press the button below to open Google AI Studio.\n2. Sign in with any Google account.\n3. Press \"Create API key\".\n4. If it asks for a project, choose \"Create project\" and wait a few seconds.\n5. Copy the long code it shows (starts with AIza) and paste it in the box here.",
                "إزاي تجيب المفتاح، خمس خطوات:\n١. اضغط الزرار اللي تحت عشان تفتح Google AI Studio.\n٢. سجّل دخول بأي حساب جوجل.\n٣. اضغط \"Create API key\".\n٤. لو طلب منك مشروع، اختار \"Create project\" واستنى ثواني.\n٥. انسخ الكود الطويل اللي هيظهر (بيبدأ بـ AIza) والصقه في الخانة اللي تحت."));

            var keyBox = new TextBox { Width = Math.Max(420, (pageHost?.ClientSize.Width ?? 920) - 200), UseSystemPasswordChar = true, Font = new Font("Segoe UI", 11), BackColor = Dark ? Color.FromArgb(13, 20, 33) : Color.White, ForeColor = MainText, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 6, 0, 10), PlaceholderText = "AIza..." };
            AddContent(setup, keyBox);
            var status = new Label { Text = "", AutoSize = true, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10.5f), MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0), Margin = new Padding(0, 6, 0, 6) };
            var setupRow = ButtonRow();
            setupRow.Controls.Add(Action(L("Open Google AI Studio", "افتح Google AI Studio"), () => { try { Process.Start(new ProcessStartInfo("https://aistudio.google.com/apikey") { UseShellExecute = true }); } catch (Exception ex) { status.Text = ex.Message; } }));
            setupRow.Controls.Add(SecondaryAction(L("Save key", "احفظ المفتاح"), () =>
            {
                try
                {
                    AiAdvisor.SaveKey(keyBox.Text);
                    BeginInvoke(new System.Action(() => { DiscardPage("ai"); ShowPage("ai", animate: false); }));
                    SetStatus(L("AI key saved on this PC, encrypted.", "مفتاح الـ AI اتحفظ على الجهاز مشفّر."));
                }
                catch (Exception ex) { status.Text = ex.Message; }
            }));
            AddContent(setup, setupRow);
            AddContent(setup, status);

            var help = Card(L("If something goes wrong", "لو حصلت مشكلة"));
            AddParagraph(help, L(
                "\u2022 No internet: the assistant needs a connection; everything else in the app keeps working offline.\n\u2022 \"The key is not valid\": copy it again from AI Studio, it is long and easy to cut short.\n\u2022 \"You passed the allowed limit\": you used today's questions, or Google's free limit for the key. Wait, or use another key.\n\u2022 \"The key needs verification\": open AI Studio with the same account, finish the phone verification, then try again.\n\u2022 Nothing helps: delete the key here and paste a fresh one.",
                "\u2022 مفيش نت: المساعد محتاج اتصال، وباقي البرنامج شغال عادي من غيره.\n\u2022 \"المفتاح مش صحيح\": انسخه تاني من AI Studio، هو طويل وسهل إنه يتقص.\n\u2022 \"عدّيت الحد المسموح\": يا إما خلصت أسئلة النهاردة، يا إما جوجل حسبت حد المفتاح. استنى أو استخدم مفتاح تاني.\n\u2022 \"المفتاح محتاج تحقق\": افتح AI Studio بنفس الحساب وكمّل تحقق الموبايل وجرّب تاني.\n\u2022 لو مفيش حاجة نفعت: امسح المفتاح من هنا والصق واحد جديد."));
            body.Controls.Add(setup); body.Controls.Add(help);
            return;
        }

        var ask = Card(L("Ask about your PC", "اسأل عن جهازك"));
        var head = new Label { Text = string.Format(L("Key {0}  ·  {1} of {2} questions left today", "المفتاح {0}  ·  باقي {1} من {2} سؤال النهاردة"), AiAdvisor.MaskedKey(), AiAdvisor.RemainingToday(), AiAdvisor.DailyFreeLimit), AutoSize = true, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 0, 0, 10) };
        AddContent(ask, head);
        AddParagraph(ask, L("The assistant sees the same numbers this app shows you: hardware, free space, top programs, network quality. It only ever answers in text and never runs anything by itself.",
            "المساعد بيشوف نفس الأرقام اللي البرنامج بيوريك: المكونات، المساحة، أعلى البرامج، جودة الشبكة. وهو بيجاوب بكلام بس ومش بينفّذ أي حاجة لوحده."));
        var question = new TextBox { Multiline = true, Height = 78, Width = Math.Max(420, (pageHost?.ClientSize.Width ?? 920) - 96), Font = new Font("Segoe UI", 11), BackColor = Dark ? Color.FromArgb(13, 20, 33) : Color.White, ForeColor = MainText, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 4, 0, 10), PlaceholderText = L("Why does my game stutter?", "ليه اللعبة بتتقطع عندي؟") };
        AddContent(ask, question);
        var answer = Report(string.Empty, 320);
        AddContent(ask, answer);
        var askRow = ButtonRow();
        Button analyze = null!;
        Button askButton = null!;
        void RefreshHead() => head.Text = string.Format(L("Key {0}  ·  {1} of {2} questions left today", "المفتاح {0}  ·  باقي {1} من {2} سؤال النهاردة"), AiAdvisor.MaskedKey(), AiAdvisor.RemainingToday(), AiAdvisor.DailyFreeLimit);
        async Task RunAsk(string prompt)
        {
            analyze.Enabled = false; askButton.Enabled = false;
            answer.Text = L("Thinking…", "بيفكر…");
            UseWaitCursor = true;
            try { answer.Text = await AiAdvisor.AskAsync(prompt, CancellationToken.None); }
            catch (Exception ex) { answer.Text = ex.Message; }
            finally { analyze.Enabled = true; askButton.Enabled = true; UseWaitCursor = false; RefreshHead(); }
        }
        analyze = Action(L("Analyse my PC", "حلّل جهازي"), async () =>
        {
            await RunAsk(L("Analyse this device and give me the five highest-impact, safe actions to make it faster and smoother, each tied to a real number from the data.", "حلّل الجهاز ده وقوللي أهم 5 حاجات آمنة بتفرق في السرعة والسلاسة، وكل واحدة مربوطة برقم حقيقي من البيانات."));
        });
        askRow.Controls.Add(analyze);
        askButton = SecondaryAction(L("Ask", "اسأل"), async () =>
        {
            if (string.IsNullOrWhiteSpace(question.Text)) { answer.Text = L("Type a question first.", "اكتب سؤال الأول."); return; }
            await RunAsk(question.Text);
        });
        askRow.Controls.Add(askButton);
        askRow.Controls.Add(SecondaryAction(L("What will be sent?", "هيتبعت إيه؟"), async () =>
        {
            answer.Text = L("Reading the report…", "بقرأ التقرير…");
            try { answer.Text = await Task.Run(AiAdvisor.BuildContext); }
            catch (Exception ex) { answer.Text = ex.Message; }
        }));
        askRow.Controls.Add(SecondaryAction(L("Remove key", "امسح المفتاح"), () =>
        {
            AiAdvisor.ClearKey();
            BeginInvoke(new System.Action(() => { DiscardPage("ai"); ShowPage("ai", animate: false); }));
        }));
        AddContent(ask, askRow);
        body.Controls.Add(ask);
    }

    private void BuildNetwork(FlowLayoutPanel body)
    {
        var live = Card(L("Connection quality", "جودة الاتصال"));
        AddParagraph(live, L(
            "Ping is how long a packet takes to reach your router and come back. Jitter is how much that time jumps around, and packet loss counts the replies that never arrived. In games a steady connection matters more than a fast one.",
            "البينج هو الوقت اللي الباكيت بياخده لحد الراوتر ويرجع. الـ jitter هو مقدار تقلب الوقت ده، وفقد الحزم هو عدد الردود اللي مجتش. في الألعاب الثبات أهم من السرعة."));
        var targetLabel = new Label { AutoSize = true, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 0, 0, 6), Text = L("Not measured yet.", "لسه ماتقاسش.") };
        var big = new Label { Text = "—", Font = new Font("Segoe UI", 26, FontStyle.Bold), ForeColor = MainText, AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
        var verdict = new Label { Text = "", Font = new Font("Segoe UI", 13, FontStyle.Bold), ForeColor = SecondaryText, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
        var detail = new Label { Text = "", Font = new Font("Segoe UI", 11.5f), ForeColor = SecondaryText, AutoSize = true, Margin = new Padding(0, 0, 0, 12) };
        var chart = new LatencyChart { Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 920) - 96), Height = 100, Margin = new Padding(0, 0, 0, 14), Accent = accent, GridColor = Dark ? Color.FromArgb(32, 46, 66) : Color.FromArgb(224, 232, 243) };
        AddContent(live, targetLabel); AddContent(live, big); AddContent(live, verdict); AddContent(live, detail); AddContent(live, chart);

        CancellationTokenSource? measuring = null;
        void Show(NetworkTuning.Stats stats)
        {
            if (stats is null) return;
            big.Text = stats.HasData ? string.Format("{0:0} ms", stats.Avg) : "—";
            detail.Text = string.Format(L("Min {0:0} ms · Max {1:0} ms · Jitter {2:0} ms · Loss {3:0.0}%  ({4} of {5} replies)", "أقل {0:0} مللي · أعلى {1:0} مللي · تذبذب {2:0} مللي · فقد {3:0.0}%  ({4} من {5} رد)"), stats.Min, stats.Max, stats.Jitter, stats.LossPct, stats.Received, stats.Sent);
            var quality = NetworkTuning.Verdict(stats);
            verdict.Text = quality switch { "good" => L("Stable connection", "اتصال ثابت"), "ok" => L("Usable, with some spikes", "مقبول، فيه تقلبات"), "bad" => L("Unstable connection", "اتصال مش مستقر"), _ => L("No replies", "مفيش ردود") };
            verdict.ForeColor = quality switch { "good" => Color.FromArgb(46, 196, 138), "ok" => Color.FromArgb(232, 170, 98), "bad" => Color.FromArgb(240, 96, 96), _ => SecondaryText };
            chart.Add(stats.Last);
        }
        var row = ButtonRow();
        row.Controls.Add(Action(L("Measure 30 seconds", "قياس 30 ثانية"), async () =>
        {
            measuring?.Cancel();
            var cts = new CancellationTokenSource(); measuring = cts;
            chart.Clear(); big.Text = "…"; verdict.Text = L("Measuring…", "بيقاس…"); verdict.ForeColor = SecondaryText;
            var target = NetworkTuning.PickTarget();
            targetLabel.Text = L("Measuring against ", "بيقاس على ") + target;
            try
            {
                var stats = await Task.Run(() => NetworkTuning.Measure(30, target, snapshot => BeginInvoke(new System.Action(() => Show(snapshot))), cts.Token));
                Show(stats);
                targetLabel.Text = L("Measured against your router: ", "اتقاس على الراوتر: ") + stats.Target;
            }
            catch (Exception ex) { targetLabel.Text = ex.Message; }
        }));
        row.Controls.Add(SecondaryAction(L("Stop", "إيقاف"), () => measuring?.Cancel()));
        AddContent(live, row);
        body.Controls.Add(live);

        var tweaks = Card(L("Network tuning for the gaming session", "تحسينات الشبكة في جلسة الألعاب"));
        AddParagraph(tweaks, L(
            "These are applied when a performance session starts and undone when it stops, when the game closes, or when this app exits. Nothing here changes your router or your internet plan, and nothing on this page can fix lag that starts outside your PC.",
            "التعديلات دي بتتطبق لما جلسة الأداء تبدأ وبترجع لما توقف أو لما اللعبة تقفل أو لما البرنامج يقفل. مفيش حاجة هنا بتغيّر الراوتر أو الباقة، ومفيش حاجة في الصفحة دي تصلح لاج جاي من بره جهازك."));

        CheckBox Option(string text, bool on) => new() { Text = text, Checked = on, AutoSize = true, ForeColor = MainText, Font = new Font("Segoe UI", 11), Margin = new Padding(0, 3, 0, 3) };
        var nagle = Option(L("Turn off Nagle so small game packets leave immediately", "قفل Nagle عشان الباكيتات الصغيرة تخرج فورًا"), true);
        var throttle = Option(L("Turn off Windows network throttling and background multimedia priority", "قفل تقييد الشبكة وأولوية المالتيميديا في الخلفية"), true);
        var nic = Option(L("Stop Windows from powering down the network adapter", "منع ويندوز إنه يوقف كارت الشبكة لتوفير الطاقة"), true);
        var background = Option(L("Pause Windows background downloads during the session so the game gets the bandwidth", "وقّف تحميلات ويندوز في الخلفية وقت الجلسة عشان اللعبة تاخد الباندويدث"), true);
        AddContent(tweaks, background);
        var qosNote = new Label { Text = L("Traffic priority (QoS) for the game is applied automatically when you start a session with a game selected.", "أولوية الترافيك (QoS) للعبة بتتطبق لوحدها لما تبدأ جلسة وانت مختار لعبة."), AutoSize = true, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10), MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0), Margin = new Padding(0, 8, 0, 10) };
        AddContent(tweaks, nagle); AddContent(tweaks, throttle); AddContent(tweaks, nic); AddContent(tweaks, qosNote);

        var stateRow = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 12) };
        networkStateLabel = new Label { AutoSize = true, Font = new Font("Segoe UI", 12.5f, FontStyle.Bold), Margin = new Padding(0, 9, 16, 0) };
        networkToggle = MakeButton("", () => { }, accent, Color.White);
        networkToggle.AutoSize = true; networkToggle.MinimumSize = new Size(190, 44); networkToggle.Margin = new Padding(0);
        stateRow.Controls.Add(networkStateLabel); stateRow.Controls.Add(networkToggle);
        AddContent(tweaks, stateRow);

        void RefreshNetworkState()
        {
            if (networkStateLabel is null || networkToggle is null) return;
            var on = NetworkTuning.IsApplied;
            networkStateLabel.Text = on ? L("●  Network tuning is ON", "●  تحسينات الشبكة شغالة") : L("●  Network tuning is OFF", "●  تحسينات الشبكة متوقفة");
            networkStateLabel.ForeColor = on ? Color.FromArgb(46, 196, 138) : SecondaryText;
            networkToggle.Text = on ? L("Turn off and restore", "أوقف ورجّع") : L("Turn on now", "شغّلها دلوقتي");
            if (networkToggle is PillButton pill)
            {
                pill.Primary = !on;
                pill.FillTop = on ? (Dark ? Color.FromArgb(66, 38, 44) : Color.FromArgb(252, 232, 232)) : ControlPaint.Light(accent, 0.16f);
                pill.FillBottom = on ? (Dark ? Color.FromArgb(56, 32, 38) : Color.FromArgb(248, 222, 222)) : accent;
                pill.TextColor = on ? Color.FromArgb(240, 110, 110) : Color.White;
                pill.OutlineColor = on ? (Dark ? Color.FromArgb(92, 52, 58) : Color.FromArgb(240, 205, 205)) : Color.Transparent;
            }
            networkToggle.Invalidate();
        }
        networkStateRefresh = RefreshNetworkState;

        var report = Report(L("Nothing applied yet.", "لسه مفيش حاجة متطبقة."), 170);
        AddContent(tweaks, report);
        networkToggle.Click += (_, _) =>
        {
            var lines = NetworkTuning.IsApplied
                ? NetworkTuning.Restore()
                : NetworkTuning.Apply(null, nagle.Checked, throttle.Checked, nic.Checked, false, background.Checked);
            report.Text = lines.Count == 0
                ? L("Nothing to change.", "مفيش حاجة تتغير.")
                : string.Join(Environment.NewLine, lines.Select(line => AppLanguage.IsEnglish ? line.En : line.Ar));
            RefreshNetworkState();
            SetStatus(NetworkTuning.IsApplied ? L("Network tuning is on.", "تحسينات الشبكة شغالة.") : L("Network settings restored.", "إعدادات الشبكة رجعت زي ما كانت."));
        };
        RefreshNetworkState();
        body.Controls.Add(tweaks);
    }

    private void BuildSecurity(FlowLayoutPanel body)
    {
        var health = Card(L("Security health", "حالة الحماية"));
        AddParagraph(health, L("Checks Defender, the firewall, Windows Update, recent system errors and the network, then tells you what needs attention. These checks only report; nothing is changed.", "بيفحص Defender والجدار الناري وويندوز أبديت وأخطاء النظام الأخيرة والشبكة، وبعدها يقولك إيه اللي محتاج انتباهك. الفحص بيعرض بس ومش بيغيّر حاجة."));
        var securityReport = Report(L("Select Check security to see the result.", "اضغط افحص الحماية عشان تشوف النتيجة."), 340);
        Button securityCheck = null!;
        securityCheck = Action(L("Check security", "افحص الحماية"), async () =>
        {
            securityCheck.Enabled = false; securityCheck.Text = L("Checking…", "جاري الفحص…"); UseWaitCursor = true;
            SetStatus(L("Checking security…", "جاري فحص الحماية…"));
            try { securityReport.Text = AppLanguage.Localize(await Task.Run(() => SystemInspector.ScanSecurity())); SetStatus(L("Security check finished", "فحص الحماية خلص")); }
            catch (Exception ex) { securityReport.Text = L("Unable to complete the check:\r\n", "مش قادر أكمل الفحص:\r\n") + ex.Message; SetStatus(L("Security check failed", "فحص الحماية ماكملش")); }
            finally { UseWaitCursor = false; if (!securityCheck.IsDisposed) { securityCheck.Enabled = true; securityCheck.Text = L("Check security", "افحص الحماية"); } }
        });
        AddContent(health, securityCheck); body.Controls.Add(health); body.Controls.Add(securityReport);

        var card = Card(L("Microsoft Defender", "Microsoft Defender"));
        AddParagraph(card, L("Run a quick or full scan using Microsoft Defender installed in Windows. Windows may request administrator permission. A full scan can take a long time.", "شغّل فحص سريع أو كامل باستخدام Microsoft Defender الموجود في ويندوز. ممكن ويندوز يطلب صلاحية مسؤول، والفحص الكامل ممكن ياخد وقت."));
        var row = ButtonRow(); row.Controls.Add(Action(L("Quick scan", "فحص سريع"), () => StartDefenderScan(false))); row.Controls.Add(SecondaryAction(L("Full scan", "فحص كامل"), () => StartDefenderScan(true))); row.Controls.Add(SecondaryAction(L("Open Windows Security", "افتح أمان ويندوز"), OpenSecurity));
        AddContent(card, row); body.Controls.Add(card);
    }

    private TableLayoutPanel Card(string title)
    {
        var p = new TableLayoutPanel { Width = Math.Max(510, (pageHost?.ClientSize.Width ?? 920) - 34), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowOnly, ColumnCount = 1, RowCount = 2, BackColor = CardColor, Padding = new Padding(26), Margin = new Padding(0, 0, 0, 22), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes };
        p.SizeChanged += (_, _) => ApplyRoundedRegion(p, 16);
        var hot = false;
        p.MouseEnter += (_, _) => { hot = true; p.Invalidate(); };
        p.MouseLeave += (_, _) => { hot = false; p.Invalidate(); };
        p.Paint += (_, e) =>
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var face = new Rectangle(0, 0, p.Width - 1, p.Height - 1);
            using (var outline = RoundedPath(face, 16))
            using (var brush = new LinearGradientBrush(face, ControlPaint.Light(CardColor, Dark ? 0.11f : 0.02f), CardColor, 90f))
                g.FillPath(brush, outline);
            using (var outline = RoundedPath(face, 16))
            using (var pen = new Pen(hot ? Color.FromArgb(165, accent) : (Dark ? Color.FromArgb(37, 51, 73) : Color.FromArgb(223, 230, 241)), hot ? 1.5f : 1f))
                g.DrawPath(pen, outline);
            using (var bar = new SolidBrush(accent))
            using (var barPath = RoundedPath(new Rectangle(AppLanguage.IsEnglish ? 0 : p.Width - 4, 16, 4, Math.Max(26, p.Height - 32)), 2))
                g.FillPath(bar, barPath);
        };
        p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); p.RowStyles.Add(new RowStyle(SizeType.AutoSize)); p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var h = new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI", 16, FontStyle.Bold), ForeColor = MainText, Margin = new Padding(0, 0, 0, 16) };
        var body = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = CardColor, Margin = new Padding(0), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes };
        p.Controls.Add(h, 0, 0); p.Controls.Add(body, 0, 1);
        foreach (Control child in p.Controls) { child.MouseEnter += (_, _) => { hot = true; p.Invalidate(); }; child.MouseLeave += (_, _) => { hot = false; p.Invalidate(); }; }
        return p;
    }
    private static FlowLayoutPanel CardBody(TableLayoutPanel card) => (FlowLayoutPanel)card.GetControlFromPosition(0, 1)!;
    internal static GraphicsPath RoundedPath(Rectangle bounds, int radius)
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
    private static void ApplyRoundedRegion(Control control, int radius)
    {
        if (control.Width < 1 || control.Height < 1) return;
        using var path = new GraphicsPath(); var d = radius * 2; var r = new Rectangle(0, 0, control.Width, control.Height);
        path.AddArc(r.Left, r.Top, d, d, 180, 90); path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90); path.CloseFigure();
        var old = control.Region; control.Region = new Region(path); old?.Dispose();
    }
    private void AddContent(TableLayoutPanel card, Control control) => CardBody(card).Controls.Add(control);
    private void AddParagraph(TableLayoutPanel card, string value) => AddContent(card, new Label { Text = value, AutoSize = true, MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 105), 0), ForeColor = SecondaryText, Font = new Font("Segoe UI", 12), Margin = new Padding(0, 3, 0, 16), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes });
    private FlowLayoutPanel ButtonRow() => new() { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0), Padding = new Padding(0) };
    private Button Action(string title, Action action) => MakeButton(title, action, accent, Color.White);
    private Button SecondaryAction(string title, Action action) => MakeButton(title, action, Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248), MainText);
    private Button MakeButton(string title, Action action, Color fill, Color fore)
    {
        var primary = fill.ToArgb() == accent.ToArgb();
        var b = new PillButton
        {
            Text = title, AutoSize = true, MinimumSize = new Size(168, 50), Height = 50,
            Margin = new Padding(0, 10, 10, 3), Padding = new Padding(18, 0, 18, 0),
            Primary = primary,
            FillTop = primary ? ControlPaint.Light(fill, 0.16f) : fill,
            FillBottom = primary ? fill : fill,
            TextColor = fore,
            OutlineColor = primary ? Color.Transparent : (Dark ? Color.FromArgb(46, 62, 86) : Color.FromArgb(214, 224, 238))
        };
        b.Click += (_, _) => action();
        return b;
    }
    private Control Metric(string title, Label value, string foot, string glyph)
    {
        var box = new Panel { Dock = DockStyle.Fill, Height = 168, BackColor = CardColor, Margin = new Padding(0, 0, 14, 0), Padding = new Padding(22) };
        box.SizeChanged += (_, _) => ApplyRoundedRegion(box, 16);
        box.Paint += (_, e) =>
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var face = new Rectangle(0, 0, box.Width - 1, box.Height - 1);
            using (var outline = RoundedPath(face, 16))
            using (var brush = new LinearGradientBrush(face, ControlPaint.Light(CardColor, Dark ? 0.12f : 0.02f), CardColor, 90f))
                g.FillPath(brush, outline);
            using (var outline = RoundedPath(face, 16))
            using (var pen = new Pen(Dark ? Color.FromArgb(37, 51, 73) : Color.FromArgb(223, 230, 241)))
                g.DrawPath(pen, outline);
        };
        var t = new Label { Text = title, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10, FontStyle.Bold), Dock = DockStyle.Top, Height = 29 };
        var f = new Label { Text = foot, ForeColor = SecondaryText, Font = new Font("Segoe UI", 9.5f), Dock = DockStyle.Bottom, Height = 28 };
        var g = new Label { Text = glyph, ForeColor = accent, Font = new Font("Segoe UI Symbol", 16, FontStyle.Bold), Dock = DockStyle.Right, Width = 35, TextAlign = ContentAlignment.TopRight };
        value.Dock = DockStyle.Fill; value.TextAlign = ContentAlignment.MiddleLeft; box.Controls.Add(value); box.Controls.Add(g); box.Controls.Add(t); box.Controls.Add(f); return box;
    }
    private TextBox Report(string initial, int height = 410) => new() { Text = initial, Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 900) - 76), Height = height, Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical, BackColor = Dark ? Color.FromArgb(13, 20, 33) : Color.FromArgb(248, 250, 253), ForeColor = MainText, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 11.5f), Margin = new Padding(0, 6, 0, 18), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes };

    private async Task LoadReport(TextBox box, Func<string> scan)
    {
        try { var result = AppLanguage.Localize(await Task.Run(scan)); if (!box.IsDisposed) box.Text = result; }
        catch (Exception ex) { if (!box.IsDisposed) box.Text = L("Unable to complete the operation:\r\n", "مش قادر أكمل العملية:\r\n") + ex.Message; }
    }
    private void RefreshLiveStats()
    {
        try { var s = SystemInspector.GetLiveStats(); if (cpuNumber is { IsDisposed: false }) cpuNumber.Text = $"{s.Cpu:0}%"; if (ramNumber is { IsDisposed: false }) ramNumber.Text = $"{s.Memory:0}%"; }
        catch { }
    }
    private void SetStatus(string message) { if (statusLabel != null) statusLabel.Text = message; }

    private void StartGameSession(ListView list)
    {
        if (list.SelectedItems.Count != 1 || list.SelectedItems[0].Tag is not ProcessEntry target) { Error(L("Select exactly one visible running app as the game or target first.", "اختار برنامج واحد ظاهر وشغال باعتباره اللعبة أو الهدف الأول.")); return; }
        if (MessageBox.Show(string.Format(L("Start a temporary performance session for {0}? Windows power use and heat may increase. The old settings will be restored when you stop or close the app.", "تبدأ جلسة أداء مؤقتة لـ {0}؟ استهلاك الكهرباء والحرارة ممكن يزيدوا. هرجّع الإعدادات القديمة لما توقف الجلسة أو تقفل البرنامج."), target.Name), "GameLagDoctor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try
        {
            var checkedEntries = list.CheckedItems.Cast<ListViewItem>().Select(item => item.Tag as ProcessEntry).Where(item => item is not null && item.Id != target.Id).Cast<ProcessEntry>().ToList();
            if (checkedEntries.Count > 0)
            {
                var names = string.Join(Environment.NewLine, checkedEntries.Select(entry => "• " + entry.Label));
                var confirmClose = string.Format(L("These checked apps will be closed before the session starts:\r\n\r\n{0}\r\n\r\nClose them now? Any unsaved work in them can be lost.", "البرامج المتعلّمة دي هتتقفل قبل ما الجلسة تبدأ:\r\n\r\n{0}\r\n\r\nأقفلها دلوقتي؟ أي شغل مش متحفظ فيها ممكن يضيع."), names);
                if (MessageBox.Show(confirmClose, "GameLagDoctor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                CloseProcesses(checkedEntries);
            }
            performance.EnableBestPerformance();
            var results = performance.Apply(target, preferGpu: true);
            SetStatus(string.Format(L("Performance session active: {0}", "جلسة الأداء شغالة: {0}"), target.Name));
            MessageBox.Show(string.Join(Environment.NewLine, results.Select(x => AppLanguage.IsEnglish ? x.En : x.Ar)), "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { Error(ex.Message); }
    }
    private void StopGameSession() { try { performance.Restore(); SetStatus(L("Previous performance settings restored", "رجّعت إعدادات الأداء القديمة")); } catch (Exception ex) { Error(ex.Message); } }
    private void RefreshProcessList(ListView list)
    {
        list.BeginUpdate(); list.Items.Clear();
        foreach (var info in SystemInspector.GetRunningUserProcesses())
        {
            var entry = new ProcessEntry(info.Id, info.Name, info.Path, info.MemoryMb);
            var item = new ListViewItem(entry.Label) { Tag = entry, ToolTipText = info.Path };
            item.SubItems.Add($"{info.MemoryMb:0} MB"); item.SubItems.Add(info.Id.ToString()); item.SubItems.Add(info.Path ?? L("Path unavailable", "المسار غير متاح"));
            list.Items.Add(item);
        }
        if (list.Items.Count > 0) list.Items[0].Selected = true; list.EndUpdate();
    }
    private void CloseCheckedApps(ListView list)
    {
        var entries = list.CheckedItems.Cast<ListViewItem>().Select(item => item.Tag as ProcessEntry).Where(item => item is not null).Cast<ProcessEntry>().ToList();
        if (entries.Count == 0) { Error(L("Check at least one application to close.", "اعمل علامة على برنامج واحد على الأقل عشان يتقفل.")); return; }
        CloseProcesses(entries);
        RefreshProcessList(list);
    }
    private bool CloseProcesses(IReadOnlyCollection<ProcessEntry> entries)
    {
        var failures = new List<string>();
        foreach (var entry in entries)
        {
            try
            {
                using var process = Process.GetProcessById(entry.Id);
                if (process.HasExited || process.MainWindowHandle == IntPtr.Zero) continue;
                process.CloseMainWindow();
                if (!process.WaitForExit(4000) && !process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    if (!process.WaitForExit(4000) && !process.HasExited) failures.Add(entry.Name);
                }
            }
            catch (Exception ex) { failures.Add($"{entry.Name}: {ex.Message}"); }
        }
        if (failures.Count > 0) MessageBox.Show(L("Some applications could not be closed:\r\n", "بعض البرامج ما اتقفلتش:\r\n") + string.Join("\r\n", failures), "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return failures.Count == 0;
    }
    private void StartDefenderScan(bool full)
    {
        var type = full ? L("full", "كامل") : L("quick", "سريع");
        if (MessageBox.Show(string.Format(L("Start a {0} Microsoft Defender scan?", "تبدأ فحص {0} باستخدام Microsoft Defender؟"), type), "Microsoft Defender", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try { WindowsSecurityService.StartDefender(full); SetStatus(L("Defender scan launched", "بدأ فحص Defender")); }
        catch (Exception ex) { Error(ex.Message); }
    }
    private void OpenSecurity()
    {
        try { Process.Start(new ProcessStartInfo("windowsdefender:") { UseShellExecute = true }); }
        catch { try { Process.Start(new ProcessStartInfo("ms-settings:windowsdefender") { UseShellExecute = true }); } catch (Exception ex) { Error(ex.Message); } }
    }
    private void Error(string detail) => MessageBox.Show(detail, "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Error);
    private void OpenWhatsAppChat()
    {
        try
        {
            var number = WhatsAppNumber.Load();
            if (number.Length < 8)
            {
                if (MessageBox.Show(L("No WhatsApp number is saved yet. Add one now?", "مفيش رقم واتساب محفوظ لحد دلوقتي. تحب تضيفه دلوقتي؟"), "GameLagDoctor", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                number = PromptForWhatsAppNumber();
                if (number.Length < 8) return;
                WhatsAppNumber.Save(number);
            }
            Process.Start(new ProcessStartInfo($"https://wa.me/{number}") { UseShellExecute = true });
        }
        catch (Exception ex) { Error(ex.Message); }
    }
    private string PromptForWhatsAppNumber()
    {
        using var dialog = new Form { Text = L("WhatsApp number", "رقم واتساب"), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, ClientSize = new Size(470, 178), BackColor = Dark ? bg : lightBg, ForeColor = MainText, RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes };
        var hint = new Label { Text = L("Enter the number with its country code, for example 201012345678. You only do this once.", "اكتب الرقم مع كود الدولة، مثال 201012345678. هتعملها مرة واحدة بس."), Bounds = new Rectangle(22, 18, 426, 44), ForeColor = SecondaryText };
        var input = new TextBox { Bounds = new Rectangle(22, 64, 426, 30), Font = new Font("Segoe UI", 11.5f), Text = WhatsAppNumber.Load() };
        var ok = new Button { Text = L("Save", "حفظ"), DialogResult = DialogResult.OK, Bounds = new Rectangle(272, 116, 176, 42), FlatStyle = FlatStyle.Flat, BackColor = accent, ForeColor = Color.White, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
        var cancel = new Button { Text = L("Cancel", "إلغاء"), DialogResult = DialogResult.Cancel, Bounds = new Rectangle(88, 116, 176, 42), FlatStyle = FlatStyle.Flat, BackColor = Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248), ForeColor = MainText, Font = new Font("Segoe UI", 10.5f) };
        ok.FlatAppearance.BorderSize = 0; cancel.FlatAppearance.BorderSize = 0;
        dialog.Controls.AddRange(new Control[] { hint, input, ok, cancel });
        dialog.AcceptButton = ok; dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK ? new string(input.Text.Where(char.IsDigit).ToArray()) : string.Empty;
    }
    private void PaintWhatsApp(Control control, Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        const string label = "bisho_cs";
        const int iconSize = 28;
        const int gap = 12;
        var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Left;
        var textSize = TextRenderer.MeasureText(g, label, control.Font, Size.Empty, flags);
        var total = textSize.Width + gap + iconSize;
        var left = Math.Max(14, (control.ClientSize.Width - total) / 2);
        var centerY = control.ClientSize.Height / 2;
        TextRenderer.DrawText(g, label, control.Font, new Rectangle(left, 0, textSize.Width + 12, control.ClientSize.Height), control.ForeColor, flags);
        var box = new Rectangle(left + textSize.Width + gap, centerY - iconSize / 2, iconSize, iconSize);
        using (var badge = new SolidBrush(control.ForeColor)) g.FillEllipse(badge, box);
        if (WhatsAppLogo.Value is { } logo)
        {
            var tint = control.BackColor;
            var matrix = new System.Drawing.Imaging.ColorMatrix(new[]
            {
                new float[] { 0, 0, 0, 0, 0 },
                new float[] { 0, 0, 0, 0, 0 },
                new float[] { 0, 0, 0, 0, 0 },
                new float[] { 0, 0, 0, 1, 0 },
                new float[] { tint.R / 255f, tint.G / 255f, tint.B / 255f, 0, 1 }
            });
            using var attributes = new System.Drawing.Imaging.ImageAttributes();
            attributes.SetColorMatrix(matrix);
            attributes.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
            var inset = Rectangle.Inflate(box, -3, -3);
            g.DrawImage(logo, inset, 0, 0, logo.Width, logo.Height, GraphicsUnit.Pixel, attributes);
        }
        else { using var pen = new Pen(control.BackColor, 1.8f); g.DrawEllipse(pen, Rectangle.Inflate(box, -3, -3)); }
    }
    private static Icon? LoadAppIcon()
    {
        try
        {
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("GameLagDoctor.app.ico");
            return stream is null ? null : new Icon(stream);
        }
        catch { return null; }
    }
    private static Image? LoadWhatsAppLogo()
    {
        try
        {
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("GameLagDoctor.whatsapp-logo.png");
            return stream is null ? null : new Bitmap(stream);
        }
        catch { return null; }
    }
}

internal sealed record ProcessEntry(int Id, string Name, string? Path, double MemoryMb) { public string Label => $"{Name}  (PID {Id})"; }

internal static class WhatsAppNumber
{
    private const string KeyPath = @"Software\GameLagDoctor";
    private const string ValueName = "WhatsApp";
    public static string Load()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            var saved = key?.GetValue(ValueName)?.ToString();
            if (!string.IsNullOrWhiteSpace(saved)) return Digits(saved!);
        }
        catch { }
        return Digits(Environment.GetEnvironmentVariable("GAME_LAG_DOCTOR_WHATSAPP") ?? string.Empty);
    }
    public static void Save(string number)
    {
        try { using var key = Registry.CurrentUser.CreateSubKey(KeyPath); key?.SetValue(ValueName, Digits(number), RegistryValueKind.String); } catch { }
    }
    private static string Digits(string value) => new(value.Where(char.IsDigit).ToArray());
}

internal sealed class BufferedPanel : Panel
{
    public BufferedPanel() { DoubleBuffered = true; }
}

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
    public void Clear() { samples.Clear(); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var background = new SolidBrush(Parent?.BackColor ?? Color.Transparent)) g.FillRectangle(background, ClientRectangle);
        var plot = new Rectangle(2, 14, Math.Max(1, Width - 8), Math.Max(1, Height - 20));
        using (var grid = new Pen(GridColor)) for (var i = 1; i < 4; i++) { var y = plot.Top + plot.Height * i / 4; g.DrawLine(grid, plot.Left, y, plot.Right, y); }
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
    private bool hover, pressed;

    public PillButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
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
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var background = new SolidBrush(Parent?.BackColor ?? Color.Transparent)) g.FillRectangle(background, ClientRectangle);
        var face = new Rectangle(0, 0, Width - 1, Height - 1);
        var top = Primary ? (hover ? ControlPaint.Light(FillTop, 0.14f) : FillTop) : (hover ? ControlPaint.Light(FillBottom, 0.22f) : FillBottom);
        var bottom = Primary ? (hover ? ControlPaint.Light(FillBottom, 0.14f) : FillBottom) : (hover ? ControlPaint.Light(FillBottom, 0.22f) : FillBottom);
        if (pressed) { top = ControlPaint.Dark(top, 0.08f); bottom = ControlPaint.Dark(bottom, 0.08f); }
        using (var path = MainForm.RoundedPath(face, 12))
        using (var brush = new LinearGradientBrush(face, top, bottom, 90f))
            g.FillPath(brush, path);
        if (OutlineColor.A > 0)
        {
            using var path = MainForm.RoundedPath(face, 12);
            using var pen = new Pen(OutlineColor);
            g.DrawPath(pen, path);
        }
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, Text, Font, face, TextColor, flags);
    }
}

internal enum NavGlyph { Home, Device, Diagnostics, Boost, Network, Assistant, Security }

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
        if (moving) { hover += (target - hover) * 0.28f; if (Math.Abs(hover - target) <= 0.02f) hover = target; }
        if (moving || Active) Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { inside = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { inside = false; base.OnMouseLeave(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var back = NavButton.Blend(BaseBack, HoverBack, Active ? Math.Max(hover, 0.55f) : hover);
        using (var path = MainForm.RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), 12)) using (var brush = new SolidBrush(back)) g.FillPath(brush, path);
        if (Active || hover > 0.02f)
        {
            using var tintPath = MainForm.RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), 12);
            using var tint = new SolidBrush(Color.FromArgb(Active ? 34 : (int)(16 * hover), Accent));
            g.FillPath(tint, tintPath);
        }
        var barAlpha = Active ? 255 : (int)(110 * hover);
        if (barAlpha > 0) { using var brush = new SolidBrush(Color.FromArgb(barAlpha, Accent)); g.FillRectangle(brush, BarOnRight ? Width - 4 : 0, 9, 4, Height - 18); }
        var iconColor = NavButton.Blend(IdleText, Accent, Active ? 1f : hover);
        var iconBox = new RectangleF(BarOnRight ? Width - 48 : 18, (Height - 22) / 2f, 22, 22);
        NavIcons.Draw(g, Icon, iconBox, iconColor, 1f + 0.12f * (Active ? 1f : hover));
        var textColor = NavButton.Blend(IdleText, ActiveText, Active ? 1f : hover);
        var textRect = BarOnRight ? new Rectangle(10, 0, Width - 58, Height) : new Rectangle(50, 0, Width - 58, Height);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | (BarOnRight ? TextFormatFlags.Right : TextFormatFlags.Left);
        TextRenderer.DrawText(g, Text, Font, textRect, textColor, flags);
        if (Active)
        {
            var radius = 3.2f + 1.1f * (float)Math.Sin(Phase);
            var cx = BarOnRight ? 12f : Width - 14f;
            using var dot = new SolidBrush(Color.FromArgb(200, Accent));
            g.FillEllipse(dot, cx - radius, Height / 2f - radius, radius * 2, radius * 2);
        }
    }

    internal static Color Blend(Color from, Color to, float amount)
    {
        var t = Math.Clamp(amount, 0f, 1f);
        return Color.FromArgb((int)(from.A + (to.A - from.A) * t), (int)(from.R + (to.R - from.R) * t), (int)(from.G + (to.G - from.G) * t), (int)(from.B + (to.B - from.B) * t));
    }
}

internal static class NavIcons
{
    public static void Draw(Graphics g, NavGlyph glyph, RectangleF box, Color color, float scale)
    {
        var state = g.Save();
        var size = Math.Min(box.Width, box.Height) * Math.Clamp(scale, 0.7f, 1.4f);
        var cx = box.X + box.Width / 2f; var cy = box.Y + box.Height / 2f;
        g.TranslateTransform(cx - size / 2f, cy - size / 2f);
        g.ScaleTransform(size / 24f, size / 24f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var path = new GraphicsPath();
        switch (glyph)
        {
            case NavGlyph.Home:
                path.AddLine(3.5f, 11f, 12f, 3.5f); path.AddLine(12f, 3.5f, 20.5f, 11f);
                path.AddLine(6f, 10.5f, 6f, 20f); path.AddLine(6f, 20f, 18f, 20f); path.AddLine(18f, 20f, 18f, 10.5f);
                g.DrawPath(pen, path);
                break;
            case NavGlyph.Device:
                using (var screen = MainForm.RoundedPath(new Rectangle(3, 4, 18, 12), 2)) g.DrawPath(pen, screen);
                g.DrawLine(pen, 12f, 16f, 12f, 20f); g.DrawLine(pen, 8f, 20.5f, 16f, 20.5f);
                break;
            case NavGlyph.Diagnostics:
                path.AddLine(2.5f, 13f, 6.5f, 13f); path.AddLine(6.5f, 13f, 9.5f, 6f); path.AddLine(9.5f, 6f, 13f, 18.5f);
                path.AddLine(13f, 18.5f, 16f, 11f); path.AddLine(16f, 11f, 21.5f, 11f);
                g.DrawPath(pen, path);
                break;
            case NavGlyph.Boost:
                path.AddLine(13.5f, 2.5f, 6f, 13.5f); path.AddLine(6f, 13.5f, 11.5f, 13.5f);
                path.AddLine(11.5f, 13.5f, 9.5f, 21.5f); path.AddLine(9.5f, 21.5f, 18f, 10.5f);
                path.AddLine(18f, 10.5f, 12.5f, 10.5f); path.AddLine(12.5f, 10.5f, 13.5f, 2.5f);
                path.CloseFigure(); g.DrawPath(pen, path);
                break;
            case NavGlyph.Network:
                g.DrawEllipse(pen, 3.5f, 3.5f, 17f, 17f);
                g.DrawArc(pen, 8.6f, 3.5f, 6.8f, 17f, 90f, 180f);
                g.DrawLine(pen, 3.5f, 12f, 20.5f, 12f);
                break;
            case NavGlyph.Assistant:
                path.AddLine(12f, 2.5f, 14.2f, 9.2f); path.AddLine(14.2f, 9.2f, 21f, 11.5f);
                path.AddLine(21f, 11.5f, 14.2f, 13.8f); path.AddLine(14.2f, 13.8f, 12f, 20.5f);
                path.AddLine(12f, 20.5f, 9.8f, 13.8f); path.AddLine(9.8f, 13.8f, 3f, 11.5f);
                path.AddLine(3f, 11.5f, 9.8f, 9.2f); path.AddLine(9.8f, 9.2f, 12f, 2.5f);
                path.CloseFigure(); g.DrawPath(pen, path);
                break;
            case NavGlyph.Security:
                path.AddLine(12f, 3f, 19.5f, 6f); path.AddLine(19.5f, 6f, 19.5f, 12.5f);
                path.AddBezier(19.5f, 12.5f, 19.5f, 17f, 16f, 20f, 12f, 21.5f);
                path.AddBezier(12f, 21.5f, 8f, 20f, 4.5f, 17f, 4.5f, 12.5f);
                path.AddLine(4.5f, 12.5f, 4.5f, 6f); path.AddLine(4.5f, 6f, 12f, 3f);
                g.DrawPath(pen, path);
                break;
        }
        g.Restore(state);
    }
}

internal static class AppTheme
{
    public enum ThemeMode { Dark, Light, Comfort }
    public static ThemeMode Mode { get; private set; } = ThemeMode.Dark;
    public static bool IsDark => Mode != ThemeMode.Light;
    public static void Load()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\GameLagDoctor");
            Mode = key?.GetValue("Theme")?.ToString() switch { "light" => ThemeMode.Light, "comfort" => ThemeMode.Comfort, _ => ThemeMode.Dark };
        }
        catch { Mode = ThemeMode.Dark; }
    }
    public static void Cycle()
    {
        Mode = Mode switch { ThemeMode.Dark => ThemeMode.Light, ThemeMode.Light => ThemeMode.Comfort, _ => ThemeMode.Dark };
        try { using var key = Registry.CurrentUser.CreateSubKey(@"Software\GameLagDoctor"); key?.SetValue("Theme", Mode switch { ThemeMode.Light => "light", ThemeMode.Comfort => "comfort", _ => "dark" }, RegistryValueKind.String); } catch { }
    }
}

internal sealed class BrandPanel : Control
{
    public BrandPanel() { DoubleBuffered = true; }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var badge = new LinearGradientBrush(new Rectangle((Width - 54) / 2, 0, 54, 54), Color.FromArgb(63, 151, 255), Color.FromArgb(77, 100, 238), 35f);
        using var round = new GraphicsPath(); round.AddRoundedRectangle(new Rectangle((Width - 54) / 2, 0, 54, 54), new Size(15, 15)); e.Graphics.FillPath(badge, round);
        using var markFont = new Font("Segoe UI", 22, FontStyle.Bold); using var markBrush = new SolidBrush(Color.White); var markSize = e.Graphics.MeasureString("G", markFont); e.Graphics.DrawString("G", markFont, markBrush, (Width - markSize.Width) / 2, 7);
        using var f = new Font("Segoe UI", 15, FontStyle.Bold); const string a = "GAME LAG", b = "DOCTOR";
        var s1 = e.Graphics.MeasureString(a, f); var s2 = e.Graphics.MeasureString(b, f);
        using var blue = new SolidBrush(Color.FromArgb(75, 176, 255)); using var white = new SolidBrush(AppTheme.IsDark ? Color.White : Color.FromArgb(34, 46, 64));
        e.Graphics.DrawString(a, f, blue, (Width - s1.Width) / 2, 58); e.Graphics.DrawString(b, f, white, (Width - s2.Width) / 2, 82);
        using var sub = new Font("Segoe UI", 8.5f); var caption = AppLanguage.T("Windows care and performance", "تشخيص وتحسين ويندوز"); var subSize = e.Graphics.MeasureString(caption, sub);
        using var subBrush = new SolidBrush(AppTheme.IsDark ? Color.FromArgb(153, 169, 192) : Color.FromArgb(102, 117, 139)); e.Graphics.DrawString(caption, sub, subBrush, (Width - subSize.Width) / 2, 111);
    }
}

internal sealed class WindowsPerformanceService
{
    private sealed class Snapshot
    {
        public string? PowerScheme { get; set; }
        public int? TargetProcessId { get; set; }
        public long? TargetStartedUtcTicks { get; set; }
        public Dictionary<int, ProcessSnapshot> Processes { get; set; } = new();
        public Dictionary<string, RegistrySnapshot> Gpu { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public bool CoreLimitCaptured { get; set; }
        public string? CoreLimitValue { get; set; }
        public bool CpuTuningCaptured { get; set; }
        public string? CoreParkingValue { get; set; }
        public string? BoostModeValue { get; set; }
    }
    private sealed class ProcessSnapshot { public long StartedUtcTicks { get; set; } public ProcessPriorityClass Priority { get; set; } }
    private sealed class RegistrySnapshot { public bool HadValue { get; set; } public string? Value { get; set; } }
    private readonly string snapshotPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameLagDoctor", "pending-performance.json");
    private Snapshot snapshot = new();

    public void RestorePending()
    {
        try
        {
            if (File.Exists(snapshotPath)) snapshot = System.Text.Json.JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(snapshotPath)) ?? new Snapshot();
            Restore();
        }
        catch { /* Keep the snapshot on disk so a later launch can retry recovery. */ }
    }

    private void SaveSnapshot()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
        var temp = snapshotPath + ".tmp";
        File.WriteAllText(temp, System.Text.Json.JsonSerializer.Serialize(snapshot));
        File.Move(temp, snapshotPath, true);
    }
    private void ClearSnapshot()
    {
        if (File.Exists(snapshotPath)) File.Delete(snapshotPath);
        snapshot = new Snapshot();
    }

    public void EnableBestPerformance()
    {
        if (snapshot.PowerScheme == null) { snapshot.PowerScheme = CurrentScheme(); SaveSnapshot(); }
        RunPower($"/SETACTIVE {BestPerformanceScheme()}");
    }
    public void RestorePowerPlan()
    {
        if (snapshot.PowerScheme == null) return;
        RunPower($"/SETACTIVE {snapshot.PowerScheme}"); snapshot.PowerScheme = null;
        if (snapshot.Processes.Count == 0 && snapshot.Gpu.Count == 0) ClearSnapshot(); else SaveSnapshot();
    }
    public bool CheckTargetExited()
    {
        if (snapshot.TargetProcessId is not int pid || snapshot.TargetStartedUtcTicks is not long started) return false;
        try { using var p = Process.GetProcessById(pid); return p.StartTime.ToUniversalTime().Ticks != started ? RestoreAndReport() : false; }
        catch (ArgumentException) { return RestoreAndReport(); }
        catch { return false; }
    }
    private bool RestoreAndReport() { Restore(); return true; }

    public static string? ReadBootValue(string name)
    {
        try
        {
            var result = SystemInspector.RunCapture("bcdedit.exe", "/enum {current}", 15000);
            foreach (var line in result.Output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
                var rest = trimmed[name.Length..].Trim();
                return rest.Length == 0 ? null : rest;
            }
        }
        catch { }
        return null;
    }
    public static int? CurrentCoreLimit()
    {
        var raw = ReadBootValue("numproc");
        return int.TryParse(raw, out var cores) && cores > 0 ? cores : null;
    }
    public void SetCoreLimit(int? cores)
    {
        if (!snapshot.CoreLimitCaptured)
        {
            snapshot.CoreLimitValue = ReadBootValue("numproc");
            snapshot.CoreLimitCaptured = true;
            SaveSnapshot();
        }
        var args = cores is int wanted ? $"/set {{current}} numproc {wanted}" : "/deletevalue {current} numproc";
        var result = SystemInspector.RunCapture("bcdedit.exe", args, 15000);
        if (result.ExitCode == 0) return;
        if (cores is null && IsMissingEntry(result.Output)) return;
        throw new InvalidOperationException(result.Output.Trim());
    }
    private static bool IsMissingEntry(string output) =>
        output.Contains("not found", StringComparison.OrdinalIgnoreCase)
        || output.Contains("Element not found", StringComparison.OrdinalIgnoreCase)
        || output.Contains("لم يتم العثور", StringComparison.Ordinal)
        || output.Contains("العثور", StringComparison.Ordinal);
    private void RestoreCoreLimit()
    {
        if (!snapshot.CoreLimitCaptured) return;
        try
        {
            var args = string.IsNullOrWhiteSpace(snapshot.CoreLimitValue) ? "/deletevalue {current} numproc" : $"/set {{current}} numproc {snapshot.CoreLimitValue}";
            SystemInspector.RunCapture("bcdedit.exe", args, 15000);
        }
        catch { }
        snapshot.CoreLimitCaptured = false; snapshot.CoreLimitValue = null; SaveSnapshot();
    }
    public bool CoreLimitExists() => !string.IsNullOrWhiteSpace(ReadBootValue("numproc"));
    public void ApplyCpuScheduling()
    {
        if (!snapshot.CpuTuningCaptured)
        {
            snapshot.CoreParkingValue = ReadPowerValue("CPMINCORES");
            snapshot.BoostModeValue = ReadPowerValue("PERFBOOSTMODE");
            snapshot.CpuTuningCaptured = true;
            SaveSnapshot();
        }
        RunPower("/SETACVALUEINDEX SCHEME_CURRENT SUB_PROCESSOR CPMINCORES 100");
        RunPower("/SETACVALUEINDEX SCHEME_CURRENT SUB_PROCESSOR PERFBOOSTMODE 2");
        RunPower("/SETACTIVE SCHEME_CURRENT");
    }
    public void RestoreCpuSchedulingNow() => RestoreCpuScheduling();
    private void RestoreCpuScheduling()
    {
        if (!snapshot.CpuTuningCaptured) return;
        try
        {
            if (!string.IsNullOrWhiteSpace(snapshot.CoreParkingValue)) RunPower($"/SETACVALUEINDEX SCHEME_CURRENT SUB_PROCESSOR CPMINCORES {ToIndex(snapshot.CoreParkingValue!)}");
            if (!string.IsNullOrWhiteSpace(snapshot.BoostModeValue)) RunPower($"/SETACVALUEINDEX SCHEME_CURRENT SUB_PROCESSOR PERFBOOSTMODE {ToIndex(snapshot.BoostModeValue!)}");
            RunPower("/SETACTIVE SCHEME_CURRENT");
        }
        catch { }
        snapshot.CpuTuningCaptured = false; snapshot.CoreParkingValue = null; snapshot.BoostModeValue = null; SaveSnapshot();
    }
    private static string ToIndex(string raw)
    {
        var value = raw.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && int.TryParse(value[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hex)) return hex.ToString();
        return int.TryParse(value, out var plain) ? plain.ToString() : "0";
    }
    private static string? ReadPowerValue(string setting)
    {
        try
        {
            var result = SystemInspector.RunCapture("powercfg.exe", $"/query SCHEME_CURRENT SUB_PROCESSOR {setting}", 8000);
            foreach (var line in result.Output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("Current AC Power Setting Index", StringComparison.OrdinalIgnoreCase)) continue;
                var colon = trimmed.IndexOf(':');
                return colon >= 0 ? trimmed[(colon + 1)..].Trim() : null;
            }
        }
        catch { }
        return null;
    }

    public List<(string En, string Ar)> Apply(ProcessEntry entry, bool preferGpu = true)
    {
        var result = new List<(string, string)>();
        try
        {
            using var p = Process.GetProcessById(entry.Id);
            if (!snapshot.Processes.ContainsKey(entry.Id)) { snapshot.Processes[entry.Id] = new ProcessSnapshot { StartedUtcTicks = p.StartTime.ToUniversalTime().Ticks, Priority = p.PriorityClass }; SaveSnapshot(); }
            snapshot.TargetProcessId = entry.Id; snapshot.TargetStartedUtcTicks = p.StartTime.ToUniversalTime().Ticks; SaveSnapshot();
            try { SetPriorityWithDebugPrivilege(p, ProcessPriorityClass.High); result.Add(("High CPU priority set for the running app.", "اتحددت أولوية أعلى للمعالج للبرنامج الشغال.")); }
            catch
            {
                try { SetPriorityWithDebugPrivilege(p, ProcessPriorityClass.AboveNormal); result.Add(("Above-normal CPU priority set; Windows denied High priority.", "اتحددت أولوية أعلى من العادية؛ ويندوز رفض أولوية High.")); }
                catch (Exception priorityError) { result.Add(($"Power plan was applied, but CPU priority could not be changed: {priorityError.Message}", $"خطة الطاقة اتفعلت، لكن ويندوز رفض تغيير أولوية المعالج: {priorityError.Message}")); }
            }
        }
        catch (Exception ex) { result.Add(($"Could not change CPU priority: {ex.Message}", $"مش قادر أغيّر أولوية المعالج: {ex.Message}")); }
        try { result.AddRange(NetworkTuning.Apply(entry.Path, true, true, true, true, true)); }
        catch (Exception ex) { result.Add(($"Network tuning was skipped: {ex.Message}", $"تحسينات الشبكة اتخطت: {ex.Message}")); }
        if (preferGpu) try
        {
            if (string.IsNullOrWhiteSpace(entry.Path)) { result.Add(("GPU preference skipped because the app path is unavailable.", "تم تخطي تفضيل كرت الشاشة لأن مسار البرنامج غير متاح.")); return result; }
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"); if (key == null) throw new InvalidOperationException("GPU preferences are unavailable.");
            if (!snapshot.Gpu.ContainsKey(entry.Path)) { snapshot.Gpu[entry.Path] = new RegistrySnapshot { HadValue = key.GetValueNames().Contains(entry.Path, StringComparer.OrdinalIgnoreCase), Value = key.GetValue(entry.Path)?.ToString() }; SaveSnapshot(); }
            key.SetValue(entry.Path, "GpuPreference=2;", RegistryValueKind.String);
            result.Add(("High-performance GPU preferred for the next launch. Reopen the app.", "اتفضّل كرت الشاشة الأقوى عند التشغيل الجاي. اقفل البرنامج وافتحه تاني."));
        }
        catch (Exception ex) { result.Add(($"Could not set GPU preference: {ex.Message}", $"مش قادر أغيّر تفضيل كرت الشاشة: {ex.Message}")); }
        return result;
    }
    public void Restore()
    {
        foreach (var item in snapshot.Processes.ToArray())
        {
            try { using var p = Process.GetProcessById(item.Key); if (p.StartTime.ToUniversalTime().Ticks == item.Value.StartedUtcTicks) p.PriorityClass = item.Value.Priority; }
            catch (ArgumentException) { /* The app exited; no restoration is needed. */ }
            catch { continue; }
            snapshot.Processes.Remove(item.Key); SaveSnapshot();
        }
        foreach (var item in snapshot.Gpu.ToArray())
        {
            try { using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"); if (k == null) continue; if (item.Value.HadValue) k.SetValue(item.Key, item.Value.Value ?? "", RegistryValueKind.String); else k.DeleteValue(item.Key, false); snapshot.Gpu.Remove(item.Key); SaveSnapshot(); }
            catch { /* Retain failed restorations for retry at next launch. */ }
        }
        try { RestorePowerPlan(); } catch { }
        try { RestoreCpuScheduling(); } catch { }
        try { RestoreCoreLimit(); } catch { }
        try { NetworkTuning.Restore(); } catch { }
        snapshot.TargetProcessId = null; snapshot.TargetStartedUtcTicks = null;
        if (snapshot.PowerScheme == null && snapshot.Processes.Count == 0 && snapshot.Gpu.Count == 0 && !snapshot.CoreLimitCaptured && !snapshot.CpuTuningCaptured) try { ClearSnapshot(); } catch { }
    }
    private static string CurrentScheme()
    {
        var r = SystemInspector.RunCapture("powercfg.exe", "/GETACTIVESCHEME", 5000);
        var m = Regex.Match(r.Output, @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
        if (r.ExitCode != 0 || !m.Success) throw new InvalidOperationException("Could not read the current power plan."); return m.Value;
    }
    private static string BestPerformanceScheme()
    {
        var r = SystemInspector.RunCapture("powercfg.exe", "/LIST", 5000);
        if (r.ExitCode != 0) throw new InvalidOperationException("Could not list Windows power plans.");
        var preferred = r.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.Contains("Ultimate Performance", StringComparison.OrdinalIgnoreCase) || line.Contains("High performance", StringComparison.OrdinalIgnoreCase) || line.Contains("أداء فائق", StringComparison.OrdinalIgnoreCase) || line.Contains("أداء عالي", StringComparison.OrdinalIgnoreCase))
            .Select(line => Regex.Match(line, @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}").Value)
            .FirstOrDefault(guid => !string.IsNullOrWhiteSpace(guid));
        return string.IsNullOrWhiteSpace(preferred) ? CurrentScheme() : preferred;
    }
    private static void SetPriorityWithDebugPrivilege(Process process, ProcessPriorityClass priority)
    {
        try { process.PriorityClass = priority; return; }
        catch { EnableDebugPrivilege(); }
        var handle = OpenProcess(ProcessSetInformation | ProcessQueryLimitedInformation, false, process.Id);
        if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            if (!SetPriorityClass(handle, (uint)priority)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { CloseHandle(handle); }
    }
    private static void EnableDebugPrivilege()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            EnablePrivilege(token, "SeDebugPrivilege");
            EnablePrivilege(token, "SeIncreaseBasePriorityPrivilege");
        }
        finally { CloseHandle(token); }
    }
    private static void EnablePrivilege(IntPtr token, string name)
    {
        if (!LookupPrivilegeValue(null, name, out var luid)) throw new Win32Exception(Marshal.GetLastWin32Error());
        var privileges = new TokenPrivileges { Count = 1, Luid = luid, Attributes = SePrivilegeEnabled };
        if (!AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
        var error = Marshal.GetLastWin32Error();
        if (error != 0) throw new Win32Exception(error);
    }
    private const uint ProcessSetInformation = 0x0200, ProcessQueryLimitedInformation = 0x1000, TokenAdjustPrivileges = 0x0020, TokenQuery = 0x0008, SePrivilegeEnabled = 0x00000002;
    [StructLayout(LayoutKind.Sequential)] private struct Luid { public uint LowPart; public int HighPart; }
    [StructLayout(LayoutKind.Sequential)] private struct TokenPrivileges { public uint Count; public Luid Luid; public uint Attributes; }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetPriorityClass(IntPtr process, uint priorityClass);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool LookupPrivilegeValue(string? systemName, string name, out Luid luid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivileges newState, int bufferLength, IntPtr previousState, IntPtr returnLength);
    private static void RunPower(string args) { var r = SystemInspector.RunCapture("powercfg.exe", args, 8000); if (r.ExitCode != 0) throw new InvalidOperationException(r.Output.Trim()); }
}

internal static class WindowsSecurityService
{
    public static void StartDefender(bool full)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender", "Platform");
        var exe = Directory.Exists(root) ? Directory.GetDirectories(root).OrderByDescending(Directory.GetLastWriteTimeUtc).Select(d => Path.Combine(d, "MpCmdRun.exe")).FirstOrDefault(File.Exists) : null;
        exe ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        if (!File.Exists(exe)) throw new FileNotFoundException("Microsoft Defender command-line scanner was not found. Open Windows Security and start the scan there.");
        Process.Start(new ProcessStartInfo(exe, $"-Scan -ScanType {(full ? 2 : 1)}") { UseShellExecute = false, CreateNoWindow = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
    }
}
