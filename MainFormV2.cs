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
    private readonly Color bg = Color.FromArgb(10, 15, 27), sideBg = Color.FromArgb(14, 22, 38), cardBg = Color.FromArgb(21, 31, 49);
    private readonly Color accent = Color.FromArgb(74, 155, 255), text = Color.FromArgb(241, 246, 255), muted = Color.FromArgb(158, 174, 198);
    private readonly Color lightBg = Color.FromArgb(241, 245, 251), lightSide = Color.FromArgb(249, 251, 255), lightCard = Color.White;
    private Panel? pageHost; private Label? cpuNumber, ramNumber, pageHeading, pageSubheading, statusLabel;
    private string currentPage = "home"; private readonly System.Windows.Forms.Timer liveTimer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer motionTimer = new() { Interval = 16 }; private int motionFrame;
    private readonly System.Windows.Forms.Timer scanClock = new() { Interval = 1000 }; private Stopwatch? activeScanWatch; private Label? scanTimerLabel, scanStageLabel; private ProgressBar? scanProgressBar; private TimeSpan expectedScanDuration = TimeSpan.FromMinutes(20);
    private readonly WindowsPerformanceService performance = new();
    private readonly List<Button> navButtons = new();
    private bool Dark => AppTheme.IsDark;
    private Color Background => Dark ? bg : lightBg;
    private Color SidebarColor => Dark ? sideBg : lightSide;
    private Color CardColor => Dark ? cardBg : lightCard;
    private Color MainText => Dark ? text : Color.FromArgb(34, 46, 64);
    private Color SecondaryText => Dark ? muted : Color.FromArgb(102, 117, 139);

    public MainForm()
    {
        Text = "GameLagDoctor"; MinimumSize = new Size(1080, 720); Size = new Size(1440, 900);
        StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 10.5f); DoubleBuffered = true; AutoScaleMode = AutoScaleMode.Dpi;
        // Recover any temporary changes left behind by a crash or forced shutdown.
        performance.RestorePending();
        RenderShell();
        Shown += (_, _) => ResizeCurrentPage();
        liveTimer.Tick += (_, _) => { RefreshLiveStats(); if (performance.CheckTargetExited()) SetStatus(L("Game closed. CPU priority and power plan were restored.", "اللعبة قفلت؛ رجّعت أولوية المعالج وخطة الطاقة.")); }; liveTimer.Start();
        motionTimer.Tick += (_, _) => AnimatePage();
        scanClock.Tick += (_, _) => UpdateScanClock();
        FormClosing += (_, _) => { liveTimer.Stop(); motionTimer.Stop(); scanClock.Stop(); performance.Restore(); };
    }

    private string L(string en, string ar) => AppLanguage.T(en, ar);

    private void RenderShell()
    {
        SuspendLayout(); Controls.Clear(); navButtons.Clear(); BackColor = Background; ForeColor = MainText;
        var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Background, Padding = new Padding(0) };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 272)); frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(frame);
        frame.Controls.Add(BuildSidebar(), 0, 0);
        var main = new Panel { Dock = DockStyle.Fill, BackColor = Background, Padding = new Padding(38, 28, 38, 30) };
        frame.Controls.Add(main, 1, 0);
        var header = BuildHeader(); header.Dock = DockStyle.Top; header.Height = 96;
        pageHost = new Panel { Dock = DockStyle.Fill, BackColor = Background, AutoScroll = true, Padding = new Padding(0, 4, 8, 18) };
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
        AddNav(nav, "⌂", L("Overview", "نظرة عامة"), "home");
        AddNav(nav, "▣", L("Device details", "معلومات الجهاز"), "device");
        AddNav(nav, "◉", L("Diagnostics", "فحص المشاكل"), "diagnostics");
        AddNav(nav, "⚡", L("Game performance", "أداء الألعاب"), "boost");
        AddNav(nav, "盾", L("Security", "الحماية"), "security");
        side.Controls.Add(nav, 0, 1);
        var contact = new Button { Dock = DockStyle.Fill, Text = "bisho_cs", FlatStyle = FlatStyle.Flat, BackColor = Dark ? Color.FromArgb(13, 112, 87) : Color.FromArgb(18, 125, 94), ForeColor = Color.White, Font = new Font("Segoe UI", 11, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0), AccessibleName = "Open WhatsApp chat with bisho_cs" };
        contact.FlatAppearance.BorderSize = 0; contact.FlatAppearance.MouseOverBackColor = Color.FromArgb(18, 135, 102); contact.SizeChanged += (_, _) => ApplyRoundedRegion(contact, 12); contact.Paint += (_, e) => PaintWhatsApp(contact, e.Graphics); contact.Click += (_, _) => OpenWhatsAppChat();
        side.Controls.Add(contact, 0, 2); return side;
    }

    private void AddNav(FlowLayoutPanel nav, string icon, string title, string page)
    {
        var b = new Button { Width = 230, Height = 54, Text = $"  {icon}     {title}", TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(15, 0, 8, 0), Margin = new Padding(0, 0, 0, 10), FlatStyle = FlatStyle.Flat, BackColor = SidebarColor, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = CardColor; b.SizeChanged += (_, _) => ApplyRoundedRegion(b, 10);
        b.Paint += (_, e) => { if (currentPage == page) { using var brush = new SolidBrush(accent); var x = AppLanguage.IsEnglish ? 0 : b.Width - 4; e.Graphics.FillRectangle(brush, x, 9, 4, b.Height - 18); } };
        b.Click += (_, _) => ShowPage(page); nav.Controls.Add(b); navButtons.Add(b);
    }

    private Control BuildHeader()
    {
        var header = new Panel { BackColor = Background };
        pageHeading = new Label { AutoSize = true, Location = new Point(0, 3), Font = new Font("Segoe UI", 27, FontStyle.Bold), ForeColor = MainText, Text = "" };
        pageSubheading = new Label { AutoSize = true, Location = new Point(2, 61), Font = new Font("Segoe UI", 11.5f), ForeColor = SecondaryText, Text = "" };
        statusLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Font = new Font("Segoe UI", 10), ForeColor = SecondaryText, TextAlign = ContentAlignment.MiddleRight };
        var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Background, Padding = new Padding(0), Margin = new Padding(0) };
        var lang = ToolbarButton(AppLanguage.IsEnglish ? "عربي مصري" : "English"); lang.Click += (_, _) => { AppLanguage.Toggle(); RenderShell(); };
        var theme = ToolbarButton(Dark ? "☀  " + L("Light", "فاتح") : "☾  " + L("Dark", "داكن")); theme.Click += (_, _) => { AppTheme.Toggle(); RenderShell(); };
        actions.Controls.Add(lang); actions.Controls.Add(theme);
        header.Controls.Add(pageHeading); header.Controls.Add(pageSubheading); header.Controls.Add(statusLabel); header.Controls.Add(actions);
        header.Paint += (_, e) => { using var pen = new Pen(Dark ? Color.FromArgb(34, 47, 67) : Color.FromArgb(222, 230, 240)); e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1); };
        header.Resize += (_, _) => { actions.Location = new Point(Math.Max(0, header.ClientSize.Width - actions.Width), 8); statusLabel.Location = new Point(Math.Max(0, header.ClientSize.Width - actions.Width - statusLabel.Width - 18), 60); };
        return header;
    }

    private Button ToolbarButton(string title)
    {
        var b = new Button { Text = title, AutoSize = true, Height = 42, MinimumSize = new Size(98, 42), FlatStyle = FlatStyle.Flat, BackColor = CardColor, ForeColor = MainText, Font = new Font("Segoe UI", 10, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(7, 0, 0, 0), Padding = new Padding(12, 0, 12, 0) };
        b.FlatAppearance.BorderColor = Dark ? Color.FromArgb(50, 65, 88) : Color.FromArgb(222, 229, 239); b.SizeChanged += (_, _) => ApplyRoundedRegion(b, 9); return b;
    }

    private void ShowPage(string page, bool animate = true)
    {
        currentPage = page; if (pageHost is null) return;
        pageHost.SuspendLayout(); pageHost.Controls.Clear(); pageHost.BackColor = Background;
        for (var i = 0; i < navButtons.Count; i++)
        {
            var active = i == Array.IndexOf(new[] { "home", "device", "diagnostics", "boost", "security" }, page);
            navButtons[i].BackColor = active ? (Dark ? Color.FromArgb(30, 54, 84) : Color.FromArgb(229, 240, 255)) : SidebarColor;
            navButtons[i].ForeColor = active ? accent : SecondaryText;
            navButtons[i].Invalidate();
        }
        var title = page switch { "device" => L("Device details", "معلومات الجهاز"), "diagnostics" => L("System diagnostics", "فحص الكمبيوتر"), "boost" => L("Game performance", "أداء الألعاب"), "security" => L("Security center", "مركز الحماية"), _ => L("Performance overview", "نظرة عامة على الأداء") };
        if (pageHeading != null) pageHeading.Text = title;
        if (pageSubheading != null) pageSubheading.Text = page switch {
            "device" => L("Hardware and Windows details", "تفاصيل مكونات الجهاز وويندوز"),
            "diagnostics" => L("Review system health and Windows checks", "راجع حالة الجهاز وفحوصات ويندوز"),
            "boost" => L("Choose practical, reversible performance settings", "اختار إعدادات أداء عملية وتقدر ترجعها"),
            "security" => L("Run a scan with Microsoft Defender", "افحص الجهاز باستخدام Microsoft Defender"),
            _ => L("Live system status and useful actions", "متابعة مباشرة للجهاز وأدوات مفيدة") };
        var body = PageFlow();
        switch (page) { case "device": BuildDevice(body); break; case "diagnostics": BuildDiagnostics(body); break; case "boost": BuildBoost(body); break; case "security": BuildSecurity(body); break; default: BuildHome(body); break; }
        body.Location = new Point(0, animate ? 16 : 0); pageHost.Controls.Add(body); pageHost.ResumeLayout(true); ResizeCurrentPage();
        motionFrame = 0; motionTimer.Stop(); if (animate) motionTimer.Start();
    }

    private FlowLayoutPanel PageFlow() => new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowOnly, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Background, Margin = new Padding(0), Padding = new Padding(0), Width = Math.Max(520, (pageHost?.ClientSize.Width ?? 920) - 24), RightToLeft = RightToLeft.No };
    private void AnimatePage() { if (pageHost is null || pageHost.Controls.Count == 0) { motionTimer.Stop(); return; } motionFrame++; var t = Math.Min(1d, motionFrame / 12d); var eased = 1d - Math.Pow(1d - t, 3); var p = pageHost.Controls[0]; p.Location = new Point(0, (int)Math.Round(18 * (1d - eased))); if (motionFrame >= 12) motionTimer.Stop(); }

    private void ResizeCurrentPage()
    {
        if (pageHost is null || pageHost.Controls.Count != 1 || pageHost.Controls[0] is not FlowLayoutPanel flow) return;
        var width = Math.Max(520, pageHost.ClientSize.Width - 24); flow.MinimumSize = new Size(width, 0); flow.Width = width;
        foreach (Control c in flow.Controls)
        {
            if (c is TableLayoutPanel) { c.MinimumSize = new Size(width - 10, 0); c.Width = width - 10; }
            else if (c is TextBox) c.Width = width - 10;
        }
    }

    private void BuildHome(FlowLayoutPanel body)
    {
        var cards = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowOnly, Width = Math.Max(690, (pageHost?.ClientSize.Width ?? 920) - 38), ColumnCount = 3, RowCount = 1, BackColor = Background, Margin = new Padding(0, 0, 0, 18), Padding = new Padding(0) };
        for (int i = 0; i < 3; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        cpuNumber = new Label { Text = "—", Font = new Font("Segoe UI", 27, FontStyle.Bold), ForeColor = MainText, AutoSize = true };
        ramNumber = new Label { Text = "—", Font = new Font("Segoe UI", 27, FontStyle.Bold), ForeColor = MainText, AutoSize = true };
        cards.Controls.Add(Metric(L("CPU load", "استخدام المعالج"), cpuNumber, L("Live processor usage", "قراءة مباشرة للمعالج"), "◉"), 0, 0);
        cards.Controls.Add(Metric(L("Memory", "استخدام الرام"), ramNumber, L("RAM currently in use", "نسبة الرام المستخدمة"), "▤"), 1, 0);
        cards.Controls.Add(Metric(L("System", "النظام"), new Label { Text = Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit", Font = new Font("Segoe UI", 24, FontStyle.Bold), ForeColor = MainText, AutoSize = true }, $"{Environment.ProcessorCount} {L("logical processors", "معالج منطقي")}", "▣"), 2, 0);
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
        AddParagraph(card, L("Checks drive space, active processes, device status, startup entries, and Windows system files. These checks report findings; they do not delete files or repair Windows automatically.", "بيفحص مساحة الأقراص والبرامج الشغالة وحالة الأجهزة وبرامج بدء التشغيل وملفات ويندوز. الفحص بيعرض النتيجة بس، ومش بيمسح ملفات أو يصلّح ويندوز تلقائي."));
        var report = Report(L("Select Start scan to generate a report.", "اضغط ابدأ الفحص عشان يظهر التقرير."));
        var scanInfo = new Panel { Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 900) - 90), Height = 96, BackColor = Dark ? Color.FromArgb(17, 27, 43) : Color.FromArgb(244, 248, 253), Margin = new Padding(0, 8, 0, 8), Padding = new Padding(15), Visible = false };
        scanTimerLabel = new Label { Dock = DockStyle.Top, Height = 26, ForeColor = MainText, Font = new Font("Segoe UI", 11, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        scanStageLabel = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = SecondaryText, Font = new Font("Segoe UI", 9.5f), TextAlign = ContentAlignment.MiddleLeft };
        scanProgressBar = new ProgressBar { Dock = DockStyle.Bottom, Height = 7, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 24, Visible = false };
        scanInfo.Controls.Add(scanTimerLabel); scanInfo.Controls.Add(scanProgressBar); scanInfo.Controls.Add(scanStageLabel);
        Button start = null!;
        start = Action(L("Start scan", "ابدأ الفحص"), async () =>
        {
            start.Enabled = false; start.Text = L("Scanning…", "جاري الفحص…");
            expectedScanDuration = ReadPreviousScanDuration(); activeScanWatch = Stopwatch.StartNew();
            scanInfo.Visible = true; scanProgressBar.Visible = true; scanStageLabel.Text = L("Preparing Windows checks…", "جاري تجهيز فحوصات ويندوز…"); UpdateScanClock(); scanClock.Start();
            SetStatus(L("Scanning Windows…", "جاري فحص ويندوز…"));
            var progress = new Progress<string>(stage => { if (!IsDisposed && scanStageLabel is { IsDisposed: false }) scanStageLabel.Text = stage; });
            try
            {
                report.Text = AppLanguage.Localize(await Task.Run(() => SystemInspector.ScanWindows(progress)));
                activeScanWatch.Stop(); SavePreviousScanDuration(activeScanWatch.Elapsed);
                scanStageLabel.Text = L("Scan completed", "الفحص خلص"); SetStatus(L("Scan finished", "الفحص خلص"));
            }
            catch (Exception ex) { report.Text = L("Unable to complete the scan:\r\n", "مش قادر أكمل الفحص:\r\n") + ex.Message; scanStageLabel.Text = L("Scan ended with an error", "الفحص وقف بسبب خطأ"); SetStatus(L("Scan failed", "الفحص ماكملش")); }
            finally { scanClock.Stop(); scanProgressBar.Visible = false; if (!start.IsDisposed) { start.Enabled = true; start.Text = L("Start scan", "ابدأ الفحص"); } }
        });
        AddContent(card, start); AddContent(card, scanInfo); body.Controls.Add(card); body.Controls.Add(report);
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

        var proc = Card(L("Temporary game performance session", "جلسة أداء مؤقتة للعبة"));
        AddParagraph(proc, L("Select a running game or app. Start applies Windows High Performance and raises that process to High CPU scheduling priority right away. Stop restores the prior settings; the session also restores them when the selected app exits or GameLagDoctor closes.", "اختار لعبة أو برنامج شغال. تشغيل الجلسة بيحوّل ويندوز لأعلى أداء ويدي للعملية أولوية معالج High فورًا. الإيقاف بيرجّع الإعدادات القديمة، وكمان بترجع لما اللعبة تقفل أو تقفل GameLagDoctor."));
        AddParagraph(proc, L("This does not change CPU/GPU clock or voltage and cannot promise extra FPS. It removes Windows power-plan and scheduling limits where they apply. Keep the app open during the session.", "الجلسة دي مش بتغيّر تردد أو فولت المعالج وكرت الشاشة ومش ضمان لزيادة FPS. هي بتشيل قيود خطة الطاقة وجدولة ويندوز لما تكون مؤثرة. سيب التطبيق مفتوح طول الجلسة."));
        AddParagraph(proc, L("Only visible user applications are listed below. Select the game or app to boost, and check any other apps you want to close gracefully before starting the session. Windows services and protected system processes are never offered for closing.", "القائمة دي بتعرض برامج المستخدم المفتوحة والظاهرة فقط. اختار اللعبة أو البرنامج اللي عايز ترفع أداءه، واعمل علامة على البرامج الأخرى اللي عايز تقفلها بشكل آمن قبل بدء الجلسة. خدمات ويندوز والعمليات المحمية مش هتظهر للإغلاق."));
        var list = new ListView { Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 900) - 90), Height = 230, View = View.Details, CheckBoxes = true, FullRowSelect = true, GridLines = true, HideSelection = false, MultiSelect = false, Font = new Font("Segoe UI", 10), BackColor = Dark ? Color.FromArgb(14, 22, 36) : Color.White, ForeColor = MainText, Margin = new Padding(4, 8, 10, 4) };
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

    private void BuildSecurity(FlowLayoutPanel body)
    {
        var card = Card(L("Microsoft Defender", "Microsoft Defender"));
        AddParagraph(card, L("Run a quick or full scan using Microsoft Defender installed in Windows. Windows may request administrator permission. A full scan can take a long time.", "شغّل فحص سريع أو كامل باستخدام Microsoft Defender الموجود في ويندوز. ممكن ويندوز يطلب صلاحية مسؤول، والفحص الكامل ممكن ياخد وقت."));
        var row = ButtonRow(); row.Controls.Add(Action(L("Quick scan", "فحص سريع"), () => StartDefenderScan(false))); row.Controls.Add(SecondaryAction(L("Full scan", "فحص كامل"), () => StartDefenderScan(true))); row.Controls.Add(SecondaryAction(L("Open Windows Security", "افتح أمان ويندوز"), OpenSecurity));
        AddContent(card, row); body.Controls.Add(card);
    }

    private TableLayoutPanel Card(string title)
    {
        var p = new TableLayoutPanel { Width = Math.Max(510, (pageHost?.ClientSize.Width ?? 920) - 34), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowOnly, ColumnCount = 1, RowCount = 2, BackColor = CardColor, Padding = new Padding(26), Margin = new Padding(0, 0, 0, 22), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes };
        p.SizeChanged += (_, _) => ApplyRoundedRegion(p, 14);
        p.Paint += (_, e) => { e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; using var pen = new Pen(Dark ? Color.FromArgb(39, 54, 76) : Color.FromArgb(226, 233, 243)); e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); using var bar = new SolidBrush(accent); e.Graphics.FillRectangle(bar, AppLanguage.IsEnglish ? 0 : p.Width - 3, 18, 3, Math.Max(24, p.Height - 36)); };
        p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); p.RowStyles.Add(new RowStyle(SizeType.AutoSize)); p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var h = new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI", 16, FontStyle.Bold), ForeColor = MainText, Margin = new Padding(0, 0, 0, 16) };
        var body = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = CardColor, Margin = new Padding(0), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes };
        p.Controls.Add(h, 0, 0); p.Controls.Add(body, 0, 1); return p;
    }
    private static FlowLayoutPanel CardBody(TableLayoutPanel card) => (FlowLayoutPanel)card.GetControlFromPosition(0, 1)!;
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
    private Button MakeButton(string title, Action action, Color fill, Color fore) { var b = new Button { Text = title, AutoSize = true, MinimumSize = new Size(164, 50), Height = 50, FlatStyle = FlatStyle.Flat, BackColor = fill, ForeColor = fore, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0, 10, 10, 3), Padding = new Padding(16, 0, 16, 0) }; b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(fill, .1f); b.SizeChanged += (_, _) => ApplyRoundedRegion(b, 9); b.Click += (_, _) => action(); return b; }
    private Control Metric(string title, Label value, string foot, string glyph)
    {
        var box = new Panel { Dock = DockStyle.Fill, Height = 158, BackColor = CardColor, Margin = new Padding(0, 0, 14, 0), Padding = new Padding(20) };
        box.Paint += (_, e) => { using var pen = new Pen(Dark ? Color.FromArgb(39, 54, 76) : Color.FromArgb(226, 233, 243)); e.Graphics.DrawRectangle(pen, 0, 0, box.Width - 1, box.Height - 1); };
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
            if (checkedEntries.Count > 0) CloseProcesses(checkedEntries);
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
                if (!process.WaitForExit(1200) && !process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    if (!process.WaitForExit(2500) && !process.HasExited) failures.Add(entry.Name);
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
            var configured = Environment.GetEnvironmentVariable("GAME_LAG_DOCTOR_WHATSAPP");
            var number = new string((configured ?? string.Empty).Where(char.IsDigit).ToArray());
            if (number.Length < 8)
            {
                MessageBox.Show(L("WhatsApp contact is not configured. Set the GAME_LAG_DOCTOR_WHATSAPP environment variable to an international number, then restart the app.", "رقم واتساب مش متظبط. ضيف متغير GAME_LAG_DOCTOR_WHATSAPP لرقمك الدولي في إعدادات ويندوز، وبعدها افتح البرنامج تاني."), "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Process.Start(new ProcessStartInfo($"https://wa.me/{number}") { UseShellExecute = true });
        }
        catch (Exception ex) { Error(ex.Message); }
    }
    private void PaintWhatsApp(Control control, Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const int d = 32; var textWidth = TextRenderer.MeasureText("bisho_cs", control.Font).Width; var x = Math.Min(control.ClientSize.Width - d - 12, control.ClientSize.Width / 2 + textWidth / 2 + 9); var y = (control.ClientSize.Height - d) / 2;
        if (WhatsAppLogo.Value is { } logo) g.DrawImage(logo, new Rectangle(x, y, d, d));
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

internal static class AppTheme
{
    public static bool IsDark { get; private set; } = true;
    public static void Load() { try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\GameLagDoctor"); IsDark = k?.GetValue("Theme")?.ToString() != "light"; } catch { IsDark = true; } }
    public static void Toggle() { IsDark = !IsDark; try { using var k = Registry.CurrentUser.CreateSubKey(@"Software\GameLagDoctor"); k?.SetValue("Theme", IsDark ? "dark" : "light", RegistryValueKind.String); } catch { } }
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
        snapshot.TargetProcessId = null; snapshot.TargetStartedUtcTicks = null;
        if (snapshot.PowerScheme == null && snapshot.Processes.Count == 0 && snapshot.Gpu.Count == 0) try { ClearSnapshot(); } catch { }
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
