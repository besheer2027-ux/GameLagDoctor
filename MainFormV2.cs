using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameLagDoctor;

public sealed class MainForm : Form
{
    private readonly Color bg = Color.FromArgb(12, 17, 28), sideBg = Color.FromArgb(18, 25, 40), cardBg = Color.FromArgb(25, 35, 53);
    private readonly Color accent = Color.FromArgb(62, 145, 255), text = Color.FromArgb(237, 243, 251), muted = Color.FromArgb(153, 169, 192);
    private readonly Color lightBg = Color.FromArgb(244, 247, 251), lightSide = Color.White, lightCard = Color.White;
    private Panel? pageHost; private Label? cpuNumber, ramNumber, pageHeading, pageSubheading, statusLabel;
    private string currentPage = "home"; private readonly System.Windows.Forms.Timer liveTimer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer motionTimer = new() { Interval = 16 }; private int motionFrame;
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
        Text = "GameLagDoctor"; MinimumSize = new Size(1000, 700); Size = new Size(1320, 850);
        StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 10); DoubleBuffered = true;
        RenderShell();
        liveTimer.Tick += (_, _) => RefreshLiveStats(); liveTimer.Start();
        motionTimer.Tick += (_, _) => AnimatePage();
        FormClosing += (_, _) => { liveTimer.Stop(); motionTimer.Stop(); performance.Restore(); };
    }

    private string L(string en, string ar) => AppLanguage.T(en, ar);

    private void RenderShell()
    {
        SuspendLayout(); Controls.Clear(); navButtons.Clear(); BackColor = Background; ForeColor = MainText;
        var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Background, Padding = new Padding(0) };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 244)); frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(frame);
        frame.Controls.Add(BuildSidebar(), 0, 0);
        var main = new Panel { Dock = DockStyle.Fill, BackColor = Background, Padding = new Padding(30, 22, 30, 24) };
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
        var side = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = SidebarColor, Padding = new Padding(18, 20, 18, 18), ColumnCount = 1, RowCount = 3 };
        side.RowStyles.Add(new RowStyle(SizeType.Absolute, 108)); side.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); side.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        side.Controls.Add(new BrandPanel { Dock = DockStyle.Fill, BackColor = SidebarColor }, 0, 0);
        var nav = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = false, BackColor = SidebarColor, Padding = new Padding(0, 16, 0, 0) };
        AddNav(nav, "⌂", L("Overview", "نظرة عامة"), "home");
        AddNav(nav, "▣", L("Device details", "معلومات الجهاز"), "device");
        AddNav(nav, "◉", L("Diagnostics", "فحص المشاكل"), "diagnostics");
        AddNav(nav, "⚡", L("Game performance", "أداء الألعاب"), "boost");
        AddNav(nav, "盾", L("Security", "الحماية"), "security");
        side.Controls.Add(nav, 0, 1);
        var contact = new Button { Dock = DockStyle.Fill, Text = "bisho_cs", FlatStyle = FlatStyle.Flat, BackColor = Dark ? Color.FromArgb(17, 105, 81) : Color.FromArgb(18, 125, 94), ForeColor = Color.White, Font = new Font("Segoe UI", 10, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0) };
        contact.FlatAppearance.BorderSize = 0; contact.Paint += (_, e) => PaintWhatsApp(contact, e.Graphics); contact.Click += (_, _) => CopyWhatsApp();
        side.Controls.Add(contact, 0, 2); return side;
    }

    private void AddNav(FlowLayoutPanel nav, string icon, string title, string page)
    {
        var b = new Button { Width = 208, Height = 48, Text = $"  {icon}     {title}", TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(13, 0, 8, 0), Margin = new Padding(0, 0, 0, 8), FlatStyle = FlatStyle.Flat, BackColor = SidebarColor, ForeColor = SecondaryText, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = CardColor; b.Click += (_, _) => ShowPage(page); nav.Controls.Add(b); navButtons.Add(b);
    }

    private Control BuildHeader()
    {
        var header = new Panel { BackColor = Background };
        pageHeading = new Label { AutoSize = true, Location = new Point(0, 3), Font = new Font("Segoe UI", 22, FontStyle.Bold), ForeColor = MainText, Text = "" };
        pageSubheading = new Label { AutoSize = true, Location = new Point(2, 50), Font = new Font("Segoe UI", 9.5f), ForeColor = SecondaryText, Text = "" };
        statusLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Font = new Font("Segoe UI", 9), ForeColor = SecondaryText, TextAlign = ContentAlignment.MiddleRight };
        var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Background, Padding = new Padding(0), Margin = new Padding(0) };
        var lang = ToolbarButton(AppLanguage.IsEnglish ? "عربي مصري" : "English"); lang.Click += (_, _) => { AppLanguage.Toggle(); RenderShell(); };
        var theme = ToolbarButton(Dark ? "☀  " + L("Light", "فاتح") : "☾  " + L("Dark", "داكن")); theme.Click += (_, _) => { AppTheme.Toggle(); RenderShell(); };
        actions.Controls.Add(lang); actions.Controls.Add(theme);
        header.Controls.Add(pageHeading); header.Controls.Add(pageSubheading); header.Controls.Add(statusLabel); header.Controls.Add(actions);
        header.Resize += (_, _) => { actions.Location = new Point(Math.Max(0, header.ClientSize.Width - actions.Width), 8); statusLabel.Location = new Point(Math.Max(0, header.ClientSize.Width - actions.Width - statusLabel.Width - 18), 60); };
        return header;
    }

    private Button ToolbarButton(string title)
    {
        var b = new Button { Text = title, AutoSize = true, Height = 38, MinimumSize = new Size(92, 38), FlatStyle = FlatStyle.Flat, BackColor = CardColor, ForeColor = MainText, Font = new Font("Segoe UI", 9, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(7, 0, 0, 0), Padding = new Padding(10, 0, 10, 0) };
        b.FlatAppearance.BorderColor = Dark ? Color.FromArgb(50, 65, 88) : Color.FromArgb(222, 229, 239); return b;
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
        body.Location = new Point(0, animate ? 16 : 0); pageHost.Controls.Add(body); pageHost.ResumeLayout(true);
        motionFrame = 0; motionTimer.Stop(); if (animate) motionTimer.Start();
    }

    private FlowLayoutPanel PageFlow() => new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Background, Margin = new Padding(0), Padding = new Padding(0), Width = Math.Max(720, (pageHost?.ClientSize.Width ?? 920) - 26), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes };
    private void AnimatePage() { if (pageHost is null || pageHost.Controls.Count == 0) { motionTimer.Stop(); return; } motionFrame++; var p = pageHost.Controls[0]; p.Location = new Point(0, Math.Max(0, 16 - motionFrame * 3)); if (motionFrame >= 6) motionTimer.Stop(); }

    private void ResizeCurrentPage()
    {
        if (pageHost is null || pageHost.Controls.Count != 1 || pageHost.Controls[0] is not FlowLayoutPanel flow) return;
        var width = Math.Max(690, pageHost.ClientSize.Width - 32); flow.Width = width;
        foreach (Control c in flow.Controls) if (c is TableLayoutPanel || c is TextBox) c.Width = width;
    }

    private void BuildHome(FlowLayoutPanel body)
    {
        var cards = new TableLayoutPanel { AutoSize = true, Width = Math.Max(690, (pageHost?.ClientSize.Width ?? 920) - 38), ColumnCount = 3, RowCount = 1, BackColor = Background, Margin = new Padding(0, 0, 0, 18), Padding = new Padding(0) };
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
        Button start = null!; start = Action(L("Start scan", "ابدأ الفحص"), async () => { startBusy(true); SetStatus(L("Scanning Windows…", "جاري فحص ويندوز…")); try { await LoadReport(report, SystemInspector.ScanWindows); SetStatus(L("Scan finished", "الفحص خلص")); } finally { if (!start.IsDisposed) startBusy(false); } });
        void startBusy(bool busy) { if (start.IsDisposed) return; start.Enabled = !busy; start.Text = busy ? L("Scanning…", "جاري الفحص…") : L("Start scan", "ابدأ الفحص"); }
        AddContent(card, start); body.Controls.Add(card); body.Controls.Add(report);
    }

    private void BuildBoost(FlowLayoutPanel body)
    {
        var power = Card(L("Windows power plan", "خطة طاقة ويندوز"));
        AddParagraph(power, L("Switch to Windows High Performance and restore the previous plan when you turn this off or close GameLagDoctor.", "حوّل خطة ويندوز لأعلى أداء، والتطبيق بيرجع الخطة القديمة لما توقف الإعداد أو تقفل GameLagDoctor."));
        var powerRow = ButtonRow(); powerRow.Controls.Add(Action(L("Enable best performance", "فعّل أعلى أداء"), EnableBoost)); powerRow.Controls.Add(SecondaryAction(L("Restore previous plan", "رجّع الخطة القديمة"), DisableBoost)); AddContent(power, powerRow); body.Controls.Add(power);

        var proc = Card(L("Prioritize a running app", "خصّص الأداء لبرنامج شغال"));
        AddParagraph(proc, L("Choose a running app to set CPU priority to High and prefer the high-performance GPU the next time it launches. Close and reopen the app for the GPU preference to take effect.", "اختار برنامج شغال عشان تدي له أولوية أعلى للمعالج وتفضّل كرت الشاشة الأقوى لما تفتحه تاني. اقفل البرنامج وافتحه عشان اختيار كرت الشاشة يتطبق."));
        AddParagraph(proc, L("PID is a temporary Windows process number. ApplicationFrameHost is a Windows component that displays some app windows, not usually the game itself. High is scheduling priority; it does not guarantee more FPS.", "PID رقم مؤقت للعملية في ويندوز. ApplicationFrameHost مكوّن بيعرض نوافذ بعض التطبيقات، وغالبًا مش اللعبة نفسها. High أولوية في جدولة المعالج ومش ضمان لزيادة الـFPS."));
        var row = ButtonRow(); var list = new ComboBox { Width = 390, Height = 40, DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 10), IntegralHeight = false, MaxDropDownItems = 18, BackColor = Dark ? Color.FromArgb(14, 22, 36) : Color.White, ForeColor = MainText, Margin = new Padding(4, 10, 10, 4) };
        row.Controls.Add(list); row.Controls.Add(SecondaryAction(L("Refresh apps", "حدّث البرامج"), () => RefreshProcessList(list))); row.Controls.Add(Action(L("Apply to selected app", "طبّق على البرنامج"), () => ApplyPriority(list)));
        AddContent(proc, row); body.Controls.Add(proc); RefreshProcessList(list);

        var oc = Card(L("Clock speeds and overclocking", "تردد القطع وكسر السرعة"));
        AddParagraph(oc, L("Clock and voltage controls vary by CPU and GPU model and are not safely available through one universal Windows interface. Use manufacturer tools and monitor temperatures. GameLagDoctor does not bypass hardware protections.", "التحكم في التردد والفولت بيختلف حسب المعالج وكرت الشاشة، ومفيش طريقة موحدة وآمنة في ويندوز لكل الأجهزة. استخدم أدوات الشركة المصنعة وتابع الحرارة. GameLagDoctor مش بيتخطى حماية القطع."));
        AddContent(oc, SecondaryAction(L("View hardware report", "اعرض تقرير الجهاز"), () => ShowPage("device"))); body.Controls.Add(oc);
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
        var p = new TableLayoutPanel { Width = Math.Max(690, (pageHost?.ClientSize.Width ?? 920) - 38), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 2, BackColor = CardColor, Padding = new Padding(21), Margin = new Padding(0, 0, 0, 17), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes };
        p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); p.RowStyles.Add(new RowStyle(SizeType.AutoSize)); p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var h = new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI", 13, FontStyle.Bold), ForeColor = MainText, Margin = new Padding(0, 0, 0, 10) };
        var body = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = CardColor, Margin = new Padding(0), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes };
        p.Controls.Add(h, 0, 0); p.Controls.Add(body, 0, 1); return p;
    }
    private static FlowLayoutPanel CardBody(TableLayoutPanel card) => (FlowLayoutPanel)card.GetControlFromPosition(0, 1)!;
    private void AddContent(TableLayoutPanel card, Control control) => CardBody(card).Controls.Add(control);
    private void AddParagraph(TableLayoutPanel card, string value) => AddContent(card, new Label { Text = value, AutoSize = true, MaximumSize = new Size(Math.Max(600, (pageHost?.ClientSize.Width ?? 920) - 100), 0), ForeColor = SecondaryText, Font = new Font("Segoe UI", 9.5f), Margin = new Padding(0, 2, 0, 10), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes });
    private FlowLayoutPanel ButtonRow() => new() { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0), Padding = new Padding(0) };
    private Button Action(string title, Action action) => MakeButton(title, action, accent, Color.White);
    private Button SecondaryAction(string title, Action action) => MakeButton(title, action, Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248), MainText);
    private Button MakeButton(string title, Action action, Color fill, Color fore) { var b = new Button { Text = title, AutoSize = true, MinimumSize = new Size(156, 43), Height = 43, FlatStyle = FlatStyle.Flat, BackColor = fill, ForeColor = fore, Font = new Font("Segoe UI", 9, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0, 9, 9, 2), Padding = new Padding(12, 0, 12, 0) }; b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(fill, .08f); b.Click += (_, _) => action(); return b; }
    private Control Metric(string title, Label value, string foot, string glyph)
    {
        var box = new Panel { Dock = DockStyle.Fill, Height = 138, BackColor = CardColor, Margin = new Padding(0, 0, 12, 0), Padding = new Padding(17) };
        var t = new Label { Text = title, ForeColor = SecondaryText, Font = new Font("Segoe UI", 9, FontStyle.Bold), Dock = DockStyle.Top, Height = 26 };
        var f = new Label { Text = foot, ForeColor = SecondaryText, Font = new Font("Segoe UI", 8.5f), Dock = DockStyle.Bottom, Height = 24 };
        var g = new Label { Text = glyph, ForeColor = accent, Font = new Font("Segoe UI Symbol", 16, FontStyle.Bold), Dock = DockStyle.Right, Width = 35, TextAlign = ContentAlignment.TopRight };
        value.Dock = DockStyle.Fill; value.TextAlign = ContentAlignment.MiddleLeft; box.Controls.Add(value); box.Controls.Add(g); box.Controls.Add(t); box.Controls.Add(f); return box;
    }
    private TextBox Report(string initial) => new() { Text = initial, Width = Math.Max(680, (pageHost?.ClientSize.Width ?? 900) - 38), Height = 390, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Dark ? Color.FromArgb(14, 21, 34) : Color.FromArgb(250, 251, 253), ForeColor = MainText, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 9.5f), Margin = new Padding(0, 1, 0, 18), RightToLeft = AppLanguage.IsEnglish ? RightToLeft.No : RightToLeft.Yes };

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

    private void EnableBoost()
    {
        if (MessageBox.Show(L("Switch Windows to the High Performance power plan? Power use and heat may increase.", "تشغّل خطة أعلى أداء في ويندوز؟ ممكن استهلاك الكهرباء والحرارة يزيدوا."), "GameLagDoctor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try { performance.EnableBestPerformance(); SetStatus(L("High Performance enabled", "اتفعّل أعلى أداء")); }
        catch (Exception ex) { Error(ex.Message); }
    }
    private void DisableBoost() { try { performance.RestorePowerPlan(); SetStatus(L("Previous power plan restored", "رجعت خطة الطاقة القديمة")); } catch (Exception ex) { Error(ex.Message); } }
    private void RefreshProcessList(ComboBox list)
    {
        var selected = list.SelectedItem as ProcessEntry; list.BeginUpdate(); list.Items.Clear();
        foreach (var p in Process.GetProcesses().OrderBy(p => p.ProcessName, StringComparer.CurrentCultureIgnoreCase))
        { try { string? path = null; try { path = p.MainModule?.FileName; } catch { } list.Items.Add(new ProcessEntry(p.Id, p.ProcessName, path)); } catch { } finally { p.Dispose(); } }
        list.DisplayMember = nameof(ProcessEntry.Label); if (selected != null) for (var i = 0; i < list.Items.Count; i++) if (((ProcessEntry)list.Items[i]!).Id == selected.Id) { list.SelectedIndex = i; break; }
        if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0; list.EndUpdate();
    }
    private void ApplyPriority(ComboBox list)
    {
        if (list.SelectedItem is not ProcessEntry p) { Error(L("Select a running app first.", "اختار برنامج شغال الأول.")); return; }
        if (MessageBox.Show(string.Format(L("Set High CPU priority and prefer the performance GPU for {0}?", "تدي أولوية أعلى للمعالج وتفضّل كرت الشاشة الأقوى لـ {0}؟"), p.Name), "GameLagDoctor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        var results = performance.Apply(p);
        MessageBox.Show(string.Join(Environment.NewLine + Environment.NewLine, results.Select(s => AppLanguage.IsEnglish ? s.En : s.Ar)), "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
        SetStatus(L("App performance settings applied", "اتطبقت إعدادات أداء البرنامج"));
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
    private void CopyWhatsApp()
    {
        var number = new string((Environment.GetEnvironmentVariable("GAME_LAG_DOCTOR_WHATSAPP") ?? string.Empty).Where(char.IsDigit).ToArray());
        if (number.Length < 7)
        {
            MessageBox.Show(L("WhatsApp contact is not configured on this copy. Set the GAME_LAG_DOCTOR_WHATSAPP environment variable to an international number.", "رقم واتساب مش متظبط في النسخة دي. عيّن متغير النظام GAME_LAG_DOCTOR_WHATSAPP لرقم دولي."), "WhatsApp", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try { Clipboard.SetText(number); MessageBox.Show(L("WhatsApp contact copied to clipboard.", "نسخت رقم واتساب bisho_cs. تقدر تلزقه في واتساب."), "WhatsApp", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        catch (Exception ex) { Error(ex.Message); }
    }
    private void PaintWhatsApp(Control control, Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var d = 22; var x = control.ClientSize.Width / 2 + 43; var y = control.ClientSize.Height / 2 - d / 2;
        using var white = new SolidBrush(Color.White); using var green = new SolidBrush(Color.FromArgb(18, 110, 83));
        g.FillEllipse(white, x, y, d, d); using var f = new Font("Segoe UI Symbol", 11, FontStyle.Bold); TextRenderer.DrawText(g, "☎", f, new Point(x + 3, y + 2), green.Color);
    }
}

internal sealed record ProcessEntry(int Id, string Name, string? Path) { public string Label => $"{Name}  (PID {Id})"; }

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
        using var f = new Font("Segoe UI", 16, FontStyle.Bold); const string a = "GAME LAG", b = "DOCTOR";
        var s1 = e.Graphics.MeasureString(a, f); var s2 = e.Graphics.MeasureString(b, f);
        e.Graphics.DrawString(a, f, new SolidBrush(Color.FromArgb(75, 176, 255)), (Width - s1.Width) / 2, 5);
        e.Graphics.DrawString(b, f, new SolidBrush(AppTheme.IsDark ? Color.White : Color.FromArgb(34, 46, 64)), (Width - s2.Width) / 2, 32);
        using var sub = new Font("Segoe UI", 8.5f); var caption = AppLanguage.T("Windows care and performance", "تشخيص وتحسين ويندوز"); var s3 = e.Graphics.MeasureString(caption, sub);
        e.Graphics.DrawString(caption, sub, new SolidBrush(AppTheme.IsDark ? Color.FromArgb(153, 169, 192) : Color.FromArgb(102, 117, 139)), (Width - s3.Width) / 2, 72);
    }
}

internal sealed class WindowsPerformanceService
{
    private string? oldScheme; private bool powerChanged;
    private readonly Dictionary<int, ProcessPriorityClass> oldPriorities = new();
    private readonly Dictionary<string, (bool HadValue, string? Value)> oldGpu = new(StringComparer.OrdinalIgnoreCase);

    public void EnableBestPerformance()
    {
        if (oldScheme == null) oldScheme = CurrentScheme();
        RunPower("/SETACTIVE SCHEME_MIN"); powerChanged = true;
    }
    public void RestorePowerPlan()
    {
        if (!powerChanged || oldScheme == null) return;
        RunPower($"/SETACTIVE {oldScheme}"); powerChanged = false;
    }
    public List<(string En, string Ar)> Apply(ProcessEntry entry)
    {
        var result = new List<(string, string)>();
        try { using var p = Process.GetProcessById(entry.Id); var previous = p.PriorityClass; p.PriorityClass = ProcessPriorityClass.High; oldPriorities.TryAdd(entry.Id, previous); result.Add(("High CPU priority set for the running app.", "اتحددت أولوية أعلى للمعالج للبرنامج الشغال.")); }
        catch (Exception ex) { result.Add(($"Could not change CPU priority: {ex.Message}", $"مش قادر أغيّر أولوية المعالج: {ex.Message}")); }
        try
        {
            if (string.IsNullOrWhiteSpace(entry.Path)) throw new InvalidOperationException("The app path is unavailable.");
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"); if (key == null) throw new InvalidOperationException("GPU preferences are unavailable.");
            if (!oldGpu.ContainsKey(entry.Path)) oldGpu[entry.Path] = (key.GetValueNames().Contains(entry.Path, StringComparer.OrdinalIgnoreCase), key.GetValue(entry.Path)?.ToString());
            key.SetValue(entry.Path, "GpuPreference=2;", RegistryValueKind.String);
            result.Add(("High-performance GPU preferred for the next launch. Reopen the app.", "اتفضّل كرت الشاشة الأقوى عند التشغيل الجاي. اقفل البرنامج وافتحه تاني."));
        }
        catch (Exception ex) { result.Add(($"Could not set GPU preference: {ex.Message}", $"مش قادر أغيّر تفضيل كرت الشاشة: {ex.Message}")); }
        return result;
    }
    public void Restore()
    {
        foreach (var item in oldPriorities) try { using var p = Process.GetProcessById(item.Key); p.PriorityClass = item.Value; } catch { }
        oldPriorities.Clear();
        try { using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"); if (k != null) foreach (var item in oldGpu) { try { if (item.Value.HadValue) k.SetValue(item.Key, item.Value.Value ?? "", RegistryValueKind.String); else k.DeleteValue(item.Key, false); } catch { } } } catch { }
        oldGpu.Clear(); try { RestorePowerPlan(); } catch { }
    }
    private static string CurrentScheme()
    {
        var r = SystemInspector.RunCapture("powercfg.exe", "/GETACTIVESCHEME", 5000);
        var m = Regex.Match(r.Output, @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
        if (r.ExitCode != 0 || !m.Success) throw new InvalidOperationException("Could not read the current power plan."); return m.Value;
    }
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
