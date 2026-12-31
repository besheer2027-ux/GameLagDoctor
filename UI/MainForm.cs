using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Formatting;
using GameLagDoctor.Models;
using GameLagDoctor.Services;

namespace GameLagDoctor.UI;

/// <summary>
/// The window: sidebar, header and the page host. Pages live in their own partial files under
/// Pages/, so the shell stays readable and a page can be changed without touching the rest.
/// </summary>
public sealed partial class MainForm : Form
{
    private static readonly Lazy<Image?> WhatsAppLogo = new(LoadWhatsAppLogo);

    private Color bg = Color.FromArgb(9, 13, 23), sideBg = Color.FromArgb(12, 18, 31), cardBg = Color.FromArgb(19, 27, 43);
    private Color accent = Color.FromArgb(86, 150, 255), text = Color.FromArgb(245, 249, 255), muted = Color.FromArgb(148, 165, 191);
    private readonly Color lightBg = Color.FromArgb(244, 247, 252), lightSide = Color.FromArgb(252, 253, 255), lightCard = Color.FromArgb(255, 255, 255);

    private Panel? pageHost;
    private Label? cpuNumber, ramNumber, pageHeading, pageSubheading, statusLabel;
    private string currentPage = "home";
    private readonly System.Windows.Forms.Timer liveTimer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer motionTimer = new() { Interval = 16 };
    private int motionFrame;
    private readonly System.Windows.Forms.Timer uiTimer = new() { Interval = 60 };
    // Four refreshes a second. Each refresh lays the page out again, and the numbers on it do not
    // change faster than that: ten a second kept the UI thread busy enough that a click waited
    // behind the next redraw.
    private readonly System.Windows.Forms.Timer monitorTimer = new() { Interval = 250 };
    private float uiPhase;
    private readonly List<NavButton> navButtons = new();
    private readonly Dictionary<string, Control> pageCache = new();
    private bool resizingPage;

    private readonly AppServices services = AppServices.Current;

    /// <summary>In background mode the window hides to the tray instead of ending the watcher.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool HideOnClose { get; set; }

    /// <summary>How often the saved games are looked for. Two seconds is cheap: one name lookup per profile.</summary>
    private readonly System.Windows.Forms.Timer profileTimer = new() { Interval = 2000 };

    /// <summary>
    /// Set when another copy asked this one to stop so it can restore the journal itself; this
    /// copy then closes without touching it.
    /// </summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool SkipRestoreOnClose { get; set; }

    /// <summary>True when the overlay on screen was opened for a saved game, so a game closing hides it again.</summary>
    private bool overlayOpenedForGame;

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
        Text = "GameLagDoctor";
        // Fitted to the screen it opens on: 1440x900 with a 1080x720 minimum does not fit a
        // 1366x768 laptop, and the sidebar used to run off the bottom with no way to reach it.
        var workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1440, 900);
        MinimumSize = new Size(Math.Min(1080, workArea.Width - 40), Math.Min(700, workArea.Height - 40));
        Size = new Size(Math.Min(1440, workArea.Width - 40), Math.Min(900, workArea.Height - 40));
        if (AppIcon.Load() is { } appIcon) Icon = appIcon;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10.5f);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;

        RenderShell();
        Shown += (_, _) =>
        {
            // A tray icon in windowed mode carries a menu: one without a menu is a dead icon. In
            // background mode the watcher owns that icon and its menu, so the window leaves it be.
            if (!HideOnClose) TrayHost.Ensure(BuildTrayMenu());
            ResizeCurrentPage();
            var warm = new System.Windows.Forms.Timer { Interval = 900 };
            warm.Tick += (_, _) => { warm.Stop(); warm.Dispose(); PrebuildPages(); };
            warm.Start();
        };
        liveTimer.Tick += (_, _) =>
        {
            RefreshLiveStats();
            try { UpdateSessionTimer(); } catch { }
            try
            {
                if (services.Frames.TakeFallbackRequest())
                    _ = Task.Run(() => services.Frames.StartFollowingEverything(out _, out _));
            }
            catch { }
            try { HandleSessionTimer(); } catch { }
            // The restore behind this check stops processes and rewrites power settings, so it runs
            // on a task; only the report comes back to the window.
            if (!checkingGameExit)
            {
                checkingGameExit = true;
                _ = Task.Run(() =>
                {
                    try
                    {
                        if (!services.AutoApply.CheckTargetExit(out var closed, out var remaining)) return;
                        try { BeginInvoke((Action)(() => OnGameClosed(closed, remaining))); } catch { }
                    }
                    catch { }
                    finally { checkingGameExit = false; }
                });
            }
        };
        liveTimer.Start();
        profileTimer.Tick += (_, _) => WatchSavedGames();
        profileTimer.Start();
        uiTimer.Tick += (_, _) => TickUi();
        // Started on hover only: sixteen invalidations a second on every nav button, on every page,
        // was work nobody could see.
        monitorTimer.Tick += (_, _) => { try { liveMonitorRefresh?.Invoke(); } catch { } };
        motionTimer.Tick += (_, _) => AnimatePage();
        FormClosing += (_, e) =>
        {
            // Another copy is restoring the journal: stop, even in background mode, and touch nothing.
            if (SkipRestoreOnClose)
            {
                TrayHost.Shutdown();
                profileTimer.Stop(); profileTimer.Dispose();
                profileWatch?.Stop(); profileWatch?.Dispose();
                OverlayHost.Shutdown();
                liveTimer.Stop(); motionTimer.Stop(); uiTimer.Stop(); monitorTimer.Stop();
                liveTimer.Dispose(); motionTimer.Dispose(); uiTimer.Dispose(); monitorTimer.Dispose();
                // Stopping the capture waits for PresentMon's ETW session, so it does not run on
                // the thread that is closing the window.
                _ = Task.Run(() => { try { services.Frames.Stop(); } catch { } });
                try { services.Machine.Stop(); } catch { }
                try { latencyTimer.Stop(); services.Latency.Stop(); } catch { }
                AppLog.Current.Info("closed without restoring: another copy is putting the machine back");
                return;
            }
            if (HideOnClose && e.CloseReason == CloseReason.UserClosing)
            {
                // Background mode: the tray already belongs to the watcher, so this only hides the
                // window instead of creating a second icon or ending the watcher.
                e.Cancel = true;
                Hide();
                SetStatus(S.BackgroundStillWatching);
                return;
            }
            TrayHost.Shutdown();
            profileTimer.Stop(); profileTimer.Dispose();
            profileWatch?.Stop(); profileWatch?.Dispose();
            OverlayHost.Shutdown();
            liveTimer.Stop(); motionTimer.Stop(); uiTimer.Stop(); monitorTimer.Stop();
            liveTimer.Dispose(); motionTimer.Dispose(); uiTimer.Dispose(); monitorTimer.Dispose();
            try { services.Machine.Stop(); } catch { }
            try { latencyTimer.Stop(); services.Latency.Stop(); } catch { }
            // Putting everything back runs powercfg, sc.exe and bcdedit, so it takes seconds. It
            // runs off the UI thread and the close waits a bounded time for it: closing during a
            // session start must not freeze the window until the start finishes. The wait used to
            // be twenty seconds, which on a slow machine read as the app hanging on close; five is
            // enough for a restore that is already under way. If it is still going after that, the
            // journal on disk is what undoes it on the next launch, and the log says so instead of
            // the exit looking clean.
            var restore = Task.Run(() =>
            {
                // Stopping the capture waits for PresentMon's ETW session to be cleaned up, which
                // takes seconds; it belongs with the restore, not in the middle of the close.
                try { services.Frames.Stop(); } catch { }
                return services.Performance.Restore();
            });
            if (!restore.Wait(TimeSpan.FromSeconds(5)))
                AppLog.Current.Warn("on exit, the restore is still running after 5 seconds; whatever is left stays in the journal for the next launch");
            else if (restore.Result > 0)
                AppLog.Current.Warn($"on exit, {restore.Result} settings could not be put back and stay in the journal");
        };
    }

    private void RenderShell()
    {
        ApplyPalette();
        SuspendLayout();
        // The old page tree is disposed rather than orphaned: clearing the caches without
        // disposing leaked a full set of pages (and their fonts and handles) on every rebuild.
        // Disposing a control removes it from its parent's collection, so enumerating that
        // collection while disposing throws on the next step - which broke every language and
        // theme switch. Take them off the collection first, then dispose.
        while (Controls.Count > 0)
        {
            var child = Controls[0];
            Controls.RemoveAt(0);
            try { child.Dispose(); } catch { }
        }
        navButtons.Clear();
        foreach (var page in pageCache.Values) { try { page.Dispose(); } catch { } }
        pageCache.Clear();
        BackColor = Background;
        ForeColor = MainText;

        var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Background, Padding = new Padding(0) };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 272));
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(frame);
        frame.Controls.Add(BuildSidebar(), 0, 0);

        var main = new GradientPanel { Dock = DockStyle.Fill, BackColor = Background, TopColor = Background, BottomColor = ControlPaint.Dark(Background, 0.10f), Padding = new Padding(38, 28, 38, 30) };
        frame.Controls.Add(main, 1, 0);
        var header = BuildHeader();
        header.Dock = DockStyle.Top;
        header.Height = 96;
        pageHost = new GradientPanel { Dock = DockStyle.Fill, BackColor = Background, TopColor = Background, BottomColor = ControlPaint.Dark(Background, 0.10f), AutoScroll = true, Padding = new Padding(0, 4, 8, 18) };
        pageHost.Resize += (_, _) => ResizeCurrentPage();
        main.Controls.Add(pageHost);
        main.Controls.Add(header);
        ShowPage(currentPage, animate: false);
        ResumeLayout(true);
    }

    private FlowLayoutPanel? navList;
    private Panel? navViewport;
    private int navScroll;

    private Control BuildSidebar()
    {
        var side = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = SidebarColor, Padding = new Padding(20, 22, 20, 18), ColumnCount = 1, RowCount = 3 };
        side.RowStyles.Add(new RowStyle(SizeType.Absolute, 132));
        side.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        side.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        side.Controls.Add(new BrandPanel { Dock = DockStyle.Fill, BackColor = SidebarColor }, 0, 0);

        // The list scrolls without a scrollbar. A native one took seventeen pixels off every item
        // and drew the arrows and the trough he marked, and the fixed 232px items then overflowed
        // sideways as well, which is what cut the contact button in half. Items are laid out at the
        // column width here, so there is nothing to scroll sideways, and the wheel moves the list
        // only when it is taller than the space.
        navScroll = 0;
        var viewport = new Panel { Dock = DockStyle.Fill, BackColor = SidebarColor, Margin = new Padding(0), Padding = new Padding(0) };
        var nav = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = SidebarColor,
            Margin = new Padding(0),
            Padding = new Padding(0),
            Location = Point.Empty
        };
        navList = nav;
        navViewport = viewport;
        AddNav(nav, NavGlyph.Home, S.Overview, "home");
        AddNav(nav, NavGlyph.Device, S.DeviceDetails, "device");
        AddNav(nav, NavGlyph.Diagnostics, S.Diagnostics, "diagnostics");
        AddNav(nav, NavGlyph.LiveMonitor, S.LiveMonitor, "live");
        AddNav(nav, NavGlyph.Boost, S.GamePerformance, "boost");
        AddNav(nav, NavGlyph.Profiles, S.GameProfiles, "profiles");
        AddNav(nav, NavGlyph.Network, S.Network, "network");
        AddNav(nav, NavGlyph.Assistant, S.AIAssistant, "ai");
        AddNav(nav, NavGlyph.Security, S.Security, "security");
        viewport.Controls.Add(nav);
        viewport.Resize += (_, _) => LayoutNav();
        viewport.MouseWheel += (_, e) => ScrollNav(-Math.Sign(e.Delta) * 45);
        nav.MouseWheel += (_, e) => ScrollNav(-Math.Sign(e.Delta) * 45);
        side.Controls.Add(viewport, 0, 1);

        // The contact button lives in a footer that never scrolls and is never clipped: it is a
        // fixed row of the sidebar, with the same 20px margins as the list above it.
        var footer = new Panel { Dock = DockStyle.Fill, BackColor = SidebarColor, Margin = new Padding(0), Padding = new Padding(0, 14, 0, 0) };
        var contact = new Button
        {
            Dock = DockStyle.Fill,
            Text = string.Empty,
            FlatStyle = FlatStyle.Flat,
            BackColor = Dark ? Color.FromArgb(13, 112, 87) : Color.FromArgb(18, 125, 94),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 11, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0),
            AccessibleName = "Open WhatsApp chat with bisho_cs"
        };
        contact.FlatAppearance.BorderSize = 0;
        contact.FlatAppearance.MouseOverBackColor = Color.FromArgb(18, 135, 102);
        contact.SizeChanged += (_, _) => UiGeometry.ApplyRoundedRegion(contact, 12);
        contact.Paint += (_, e) => PaintWhatsApp(contact, e.Graphics);
        contact.Click += (_, _) => OpenWhatsAppChat();
        footer.Controls.Add(contact);
        side.Controls.Add(footer, 0, 2);
        return side;
    }

    /// <summary>
    /// Lays the list out at the column width and keeps the wheel offset inside the list. Called on
    /// every resize, because the sidebar is rebuilt when the window, the language or the theme changes.
    /// </summary>
    private void LayoutNav()
    {
        if (navList is null || navViewport is null || navList.IsDisposed || navViewport.IsDisposed) return;
        var width = Math.Max(0, navViewport.ClientSize.Width);
        if (width <= 0) return;
        foreach (Control item in navList.Controls)
        {
            item.Width = width;
            item.Margin = new Padding(0, 0, 0, 4);
        }
        var limit = Math.Max(0, navList.PreferredSize.Height - navViewport.ClientSize.Height);
        navScroll = Math.Clamp(navScroll, 0, limit);
        navList.Location = new Point(0, -navScroll);
    }

    private void ScrollNav(int delta)
    {
        if (navList is null || navViewport is null || navList.IsDisposed || navViewport.IsDisposed) return;
        var limit = Math.Max(0, navList.PreferredSize.Height - navViewport.ClientSize.Height);
        var next = Math.Clamp(navScroll + delta, 0, limit);
        if (next == navScroll) return;
        navScroll = next;
        navList.Location = new Point(0, -navScroll);
    }

    private void AddNav(FlowLayoutPanel nav, NavGlyph icon, string title, string page)
    {
        var item = new NavButton
        {
            Text = title,
            Icon = icon,
            Width = 232,
            Height = 40,
            Margin = new Padding(0, 0, 0, 4),
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            BaseBack = SidebarColor,
            HoverBack = CardColor,
            IdleText = SecondaryText,
            ActiveText = MainText,
            Accent = accent,
            BarOnRight = !Loc.IsEnglish,
            Cursor = Cursors.Hand,
            TabStop = false
        };
        item.Click += (_, _) => ShowPage(page);
        item.MouseEnter += (_, _) => uiTimer.Start();
        item.MouseLeave += (_, _) =>
        {
            var settle = new System.Windows.Forms.Timer { Interval = 260 };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                settle.Dispose();
                if (!navButtons.Any(button => button.IsHovered)) uiTimer.Stop();
            };
            settle.Start();
        };
        nav.Controls.Add(item);
        navButtons.Add(item);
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
            fadeOut.Stop();
            fadeOut.Dispose();
            try { rebuild(); }
            catch (Exception ex)
            {
                // A failed rebuild used to leave an empty window with no explanation.
                try { Error(ex.Message); } catch { }
            }
            var fadeIn = new System.Windows.Forms.Timer { Interval = 14 };
            var back = 0;
            fadeIn.Tick += (_, _) =>
            {
                back++;
                try { Opacity = Math.Min(1.0, 0.2 + back / 5.0); } catch { }
                if (back < 5) return;
                fadeIn.Stop();
                fadeIn.Dispose();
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

        var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Background, Padding = new Padding(0), Margin = new Padding(0) };
        var lang = ToolbarButton(Loc.IsEnglish ? "عربي مصري" : "English");
        lang.Click += (_, _) => AnimatedRebuild(() => { ToggleLanguage(); RenderShell(); });
        var theme = ToolbarButton(AppTheme.Mode switch
        {
            AppTheme.ThemeMode.Dark => "☀  " + S.Light,
            AppTheme.ThemeMode.Light => "◐  " + S.Comfort,
            _ => "☾  " + S.Dark
        });
        theme.Click += (_, _) => AnimatedRebuild(() => { AppTheme.Cycle(); RenderShell(); });
        actions.Controls.Add(lang);
        actions.Controls.Add(theme);
        header.Controls.Add(pageHeading);
        header.Controls.Add(pageSubheading);
        header.Controls.Add(statusLabel);
        header.Controls.Add(actions);
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(Dark ? Color.FromArgb(34, 47, 67) : Color.FromArgb(222, 230, 240));
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };
        header.Resize += (_, _) =>
        {
            actions.Location = new Point(Math.Max(0, header.ClientSize.Width - actions.Width), 8);
            statusLabel.Location = new Point(Math.Max(0, header.ClientSize.Width - actions.Width - statusLabel.Width - 18), 60);
        };
        return header;
    }

    private static void ToggleLanguage()
    {
        var settings = AppServices.Current.Settings;
        var english = !Loc.IsEnglish;
        settings.IsEnglish = english;
        LocalizationService.Current.SetLanguage(english);
    }

    private Button ToolbarButton(string title)
    {
        var button = new Button
        {
            Text = title,
            AutoSize = true,
            Height = 42,
            MinimumSize = new Size(98, 42),
            FlatStyle = FlatStyle.Flat,
            BackColor = CardColor,
            ForeColor = MainText,
            Font = new Font("Segoe UI", 10, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(7, 0, 0, 0),
            Padding = new Padding(12, 0, 12, 0)
        };
        button.FlatAppearance.BorderColor = Dark ? Color.FromArgb(50, 65, 88) : Color.FromArgb(222, 229, 239);
        button.FlatAppearance.MouseOverBackColor = Dark ? Color.FromArgb(30, 44, 66) : Color.FromArgb(236, 242, 251);
        button.SizeChanged += (_, _) => UiGeometry.ApplyRoundedRegion(button, 9);
        return button;
    }

    private void ShowPage(string page, bool animate = true)
    {
        var clock = Stopwatch.StartNew();
        currentPage = page;
        if (pageHost is null) return;
        pageHost.SuspendLayout();
        pageHost.BackColor = Background;
        for (var i = 0; i < navButtons.Count; i++)
        {
            navButtons[i].Active = i == Array.IndexOf(new[] { "home", "device", "diagnostics", "live", "boost", "profiles", "network", "ai", "security" }, page);
            navButtons[i].Invalidate();
        }
        var title = page switch
        {
            "device" => S.DeviceDetails,
            "diagnostics" => S.SystemDiagnostics,
            "live" => S.LiveMonitor,
            "boost" => S.GamePerformance,
            "profiles" => S.GameProfiles,
            "network" => S.Network,
            "ai" => S.AIAssistant,
            "security" => S.SecurityCenter,
            _ => S.PerformanceOverview
        };
        if (pageHeading != null) pageHeading.Text = title;
        if (pageSubheading != null)
            pageSubheading.Text = page switch
            {
                "device" => S.HardwareAndWindowsDetails,
                "diagnostics" => S.ReviewSystemHealthAndWindowsChecks,
                "live" => S.LiveMonitorPageSubtitle,
                "boost" => S.ChoosePracticalReversiblePerformanceSettings,
                "profiles" => S.GameProfilesPageSubtitle,
                "network" => S.MeasureYourConnectionAndSteadyIt,
                "ai" => S.ExplainsYourResultsAndWhatTo,
                "security" => S.RunAScanWithMicrosoftDefender,
                _ => S.LiveSystemStatusAndUsefulActions
            };

        Control body;
        var built = false;
        if (!pageCache.TryGetValue(page, out var existing) || existing.IsDisposed)
        {
            built = true;
            body = PageFlow();
            body.SuspendLayout();
            switch (page)
            {
                case "device": BuildDevice((FlowLayoutPanel)body); break;
                case "diagnostics": BuildDiagnostics((FlowLayoutPanel)body); break;
                case "live": BuildLiveMonitor((FlowLayoutPanel)body); break;
                case "boost": BuildBoost((FlowLayoutPanel)body); break;
                case "profiles": BuildProfiles((FlowLayoutPanel)body); break;
                case "network": BuildNetwork((FlowLayoutPanel)body); break;
                case "ai": BuildAssistant((FlowLayoutPanel)body); break;
                case "security": BuildSecurity((FlowLayoutPanel)body); break;
                default: BuildHome((FlowLayoutPanel)body); break;
            }
            body.ResumeLayout(false);
            pageCache[page] = body;
            body.Visible = false;
            pageHost.Controls.Add(body);
        }
        else body = existing;

        // Pages stay parented once built; switching only toggles visibility, so no re-layout of the page tree.
        foreach (Control other in pageHost.Controls)
            if (!ReferenceEquals(other, body) && other.Visible) other.Visible = false;
        body.Location = new Point(0, 0);
        body.Visible = true;
        body.BringToFront();
        // A cached page is already laid out; forcing a synchronous layout pass over the whole
        // host on every switch is wasted work. A freshly built page still needs it.
        pageHost.ResumeLayout(built);
        ResizeCurrentPage();
        clock.Stop();
        // How long the switch took is a measurement for the log, not a line on his screen.
        AppLog.Current.Info($"page {page} shown in {clock.Elapsed.TotalMilliseconds:0} ms");
        if (page == "network") try { networkStateRefresh?.Invoke(); } catch { }
        if (page == "boost") try { sessionStateRefresh?.Invoke(); } catch { }
        if (page == "profiles") try { profileStateRefresh?.Invoke(); } catch { }
        monitorTimer.Enabled = page == "live";
        if (page == "live")
        {
            // The machine readout only needs to run while its page is on screen.
            try { services.Machine.Start(); } catch { }
            try { liveMonitorRefresh?.Invoke(); } catch { }
        }
        else
        {
            try { services.Machine.Stop(); } catch { }
        }

        // The latency card only redraws while it is on screen; the measurement itself keeps
        // running, because the point of it is to be measuring while he plays.
        if (page == "diagnostics")
        {
            try { if (services.Latency.IsMeasuring) latencyTimer.Start(); RefreshLatency(); } catch { }
        }
        else
        {
            try { latencyTimer.Stop(); } catch { }
        }
    }

    private FlowLayoutPanel PageFlow() => new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowOnly,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        BackColor = Background,
        Margin = new Padding(0),
        Padding = new Padding(0),
        Width = Math.Max(520, (pageHost?.ClientSize.Width ?? 920) - 24),
        RightToLeft = RightToLeft.No
    };

    private void AnimatePage()
    {
        if (pageHost is null || pageHost.Controls.Count == 0) { motionTimer.Stop(); return; }
        motionFrame++;
        var t = Math.Min(1d, motionFrame / 9d);
        var eased = 1d - Math.Pow(1d - t, 3);
        var page = pageHost.Controls[0];
        page.Location = new Point(0, (int)Math.Round(14 * (1d - eased)));
        if (motionFrame >= 9) motionTimer.Stop();
    }

    private void ResizeCurrentPage()
    {
        if (resizingPage || pageHost is null) return;
        FlowLayoutPanel? flow = null;
        foreach (Control control in pageHost.Controls)
            if (control.Visible && control is FlowLayoutPanel candidate) { flow = candidate; break; }
        if (flow is null) return;
        var width = Math.Max(520, pageHost.ClientSize.Width - 24);
        if (flow.MinimumSize.Width == width) return;
        resizingPage = true;
        try
        {
            flow.SuspendLayout();
            flow.MinimumSize = new Size(width, 0);
            flow.Width = width;
            foreach (Control control in flow.Controls)
            {
                if (control is TableLayoutPanel)
                {
                    if (control.Width == width - 10) continue;
                    control.MinimumSize = new Size(width - 10, 0);
                    control.Width = width - 10;
                }
                else if (control is TextBox)
                {
                    if (control.Width != width - 10) control.Width = width - 10;
                }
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
        var queue = new Queue<string>(new[] { "device", "diagnostics", "live", "boost", "profiles", "network", "ai", "security" });
        var builder = new System.Windows.Forms.Timer { Interval = 400 };
        builder.Tick += (_, _) =>
        {
            if (queue.Count == 0) { builder.Stop(); builder.Dispose(); return; }
            var page = queue.Dequeue();
            if (pageCache.ContainsKey(page)) return;
            try
            {
                var flow = PageFlow();
                flow.SuspendLayout();
                switch (page)
                {
                    case "device": BuildDevice(flow); break;
                    case "diagnostics": BuildDiagnostics(flow); break;
                    case "live": BuildLiveMonitor(flow); break;
                    case "boost": BuildBoost(flow); break;
                    case "profiles": BuildProfiles(flow); break;
                    case "network": BuildNetwork(flow); break;
                    case "ai": BuildAssistant(flow); break;
                    default: BuildSecurity(flow); break;
                }
                flow.ResumeLayout(false);
                flow.Visible = false;
                pageHost?.Controls.Add(flow);
                pageCache[page] = flow;
            }
            catch { }
        };
        builder.Start();
    }

    private TableLayoutPanel Card(string title)
    {
        var card = new TableLayoutPanel
        {
            Width = Math.Max(510, (pageHost?.ClientSize.Width ?? 920) - 34),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowOnly,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = CardColor,
            Padding = new Padding(26),
            Margin = new Padding(0, 0, 0, 22),
            RightToLeft = Loc.IsEnglish ? RightToLeft.No : RightToLeft.Yes
        };
        card.SizeChanged += (_, _) => UiGeometry.ApplyRoundedRegion(card, 16);
        var hot = false;
        card.MouseEnter += (_, _) => { hot = true; card.Invalidate(); };
        card.MouseLeave += (_, _) => { hot = false; card.Invalidate(); };

        // The face, its outline and the accent bar are built once per size instead of on every
        // paint: a page switch repaints every card, and rebuilding three paths and a gradient
        // brush per card per paint was a large part of the cost of moving between pages.
        // One flat face, not a gradient with flat panels stacked on it: the content panel painted
        // its own solid colour over the gradient, and the seam read as a grey box inside the card.
        // The accent bar that used to sit on the outer edge is gone with it: it was drawn outside
        // the rounded corner and read as a stray blue line rather than part of the card.
        GraphicsPath? facePath = null;
        Size cachedSize = Size.Empty;
        var cachedDark = !Dark;
        card.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var face = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
            if (facePath is null || cachedSize != card.Size || cachedDark != Dark)
            {
                facePath?.Dispose();
                facePath = UiGeometry.RoundedPath(face, 16);
                cachedSize = card.Size;
                cachedDark = Dark;
            }
            using (var brush = new SolidBrush(CardColor)) g.FillPath(brush, facePath!);
            using (var pen = new Pen(hot ? Color.FromArgb(165, accent) : (Dark ? Color.FromArgb(37, 51, 73) : Color.FromArgb(223, 230, 241)), hot ? 1.5f : 1f))
                g.DrawPath(pen, facePath!);
        };
        card.Disposed += (_, _) => facePath?.Dispose();
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var heading = new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI", 16, FontStyle.Bold), ForeColor = MainText, Margin = new Padding(0, 0, 0, 16) };
        var body = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = CardColor, Margin = new Padding(0), RightToLeft = Loc.IsEnglish ? RightToLeft.No : RightToLeft.Yes };
        card.Controls.Add(heading, 0, 0);
        card.Controls.Add(body, 0, 1);
        foreach (Control child in card.Controls)
        {
            child.MouseEnter += (_, _) => { hot = true; card.Invalidate(); };
            child.MouseLeave += (_, _) => { hot = false; card.Invalidate(); };
        }
        return card;
    }

    private static FlowLayoutPanel CardBody(TableLayoutPanel card) => (FlowLayoutPanel)card.GetControlFromPosition(0, 1)!;

    private void AddContent(TableLayoutPanel card, Control control) => CardBody(card).Controls.Add(control);

    private void AddParagraph(TableLayoutPanel card, string value) => AddContent(card, new Label
    {
        Text = value,
        AutoSize = true,
        MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 105), 0),
        ForeColor = SecondaryText,
        Font = new Font("Segoe UI", 12),
        Margin = new Padding(0, 3, 0, 16),
        RightToLeft = Loc.IsEnglish ? RightToLeft.No : RightToLeft.Yes
    });

    private FlowLayoutPanel ButtonRow() => new() { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0), Padding = new Padding(0) };

    private Button Action(string title, Action action) => MakeButton(title, action, accent, Color.White);

    private Button SecondaryAction(string title, Action action) => MakeButton(title, action, Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248), MainText);

    private Button MakeButton(string title, Action action, Color fill, Color fore)
    {
        var primary = fill.ToArgb() == accent.ToArgb();
        var button = new PillButton
        {
            Text = title,
            AutoSize = true,
            MinimumSize = new Size(168, 50),
            Height = 50,
            Margin = new Padding(0, 10, 10, 3),
            Padding = new Padding(18, 0, 18, 0),
            Primary = primary,
            FillTop = primary ? ControlPaint.Light(fill, 0.16f) : fill,
            FillBottom = fill,
            TextColor = fore,
            OutlineColor = primary ? Color.Transparent : (Dark ? Color.FromArgb(46, 62, 86) : Color.FromArgb(214, 224, 238))
        };
        button.Click += (_, _) => action();
        return button;
    }

    private Control Metric(string title, Label value, string foot, NavGlyph? glyph = null) => Metric(title, value, MetricFoot(foot), glyph);

    /// <summary>A foot line the page can keep updating, for a figure that changes while the page is open.</summary>
    private Label MetricFoot(string text) => new() { Text = text, ForeColor = SecondaryText, Font = new Font("Segoe UI", 9.5f), Dock = DockStyle.Bottom, Height = 28 };

    private Control Metric(string title, Label value, Label footLabel, NavGlyph? glyph = null)
    {
        var box = new Panel { Dock = DockStyle.Fill, Height = 150, BackColor = CardColor, Margin = new Padding(0, 0, 14, 0), Padding = new Padding(22, 18, 22, 18) };
        box.SizeChanged += (_, _) => UiGeometry.ApplyRoundedRegion(box, 16);
        box.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var face = new Rectangle(0, 0, box.Width - 1, box.Height - 1);
            using var outline = UiGeometry.RoundedPath(face, 16);
            using (var brush = new SolidBrush(CardColor)) g.FillPath(brush, outline);
            using (var pen = new Pen(Dark ? Color.FromArgb(37, 51, 73) : Color.FromArgb(223, 230, 241))) g.DrawPath(pen, outline);
        };

        // The glyph sits on the title's own row and is centred against it. It used to hang in a
        // column of its own below the title's baseline, which is what made the three cards look
        // unaligned next to each other.
        var head = new Panel { Dock = DockStyle.Top, Height = 24, BackColor = CardColor, RightToLeft = RightToLeft.No };
        // Drawn with the sidebar's own icon routine, at the same stroke weight, in a fixed 20px box
        // centred on the title's row. It used to be a character from a symbol font, which brought
        // its own weight and its own baseline with it.
        if (glyph is { } drawn)
        {
            head.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var box = new RectangleF(head.Width - 20, (head.Height - 20) / 2f, 20, 20);
                NavIcons.Draw(e.Graphics, drawn, box, accent, 1f);
            };
        }
        var titleLabel = new Label
        {
            Text = title,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10, FontStyle.Bold),
            Dock = DockStyle.Fill,
            TextAlign = Loc.IsEnglish ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleRight
        };
        head.Controls.Add(titleLabel);

        value.Dock = DockStyle.Fill;
        value.TextAlign = ContentAlignment.MiddleLeft;
        value.BackColor = CardColor;
        footLabel.BackColor = CardColor;
        box.Controls.Add(value);
        box.Controls.Add(head);
        box.Controls.Add(footLabel);
        return box;
    }

    private TextBox Report(string initial, int height = 410) => new()
    {
        Text = initial,
        Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 900) - 76),
        Height = height,
        Multiline = true,
        ReadOnly = true,
        WordWrap = true,
        ScrollBars = ScrollBars.Vertical,
        BackColor = Dark ? Color.FromArgb(13, 20, 33) : Color.FromArgb(248, 250, 253),
        ForeColor = MainText,
        BorderStyle = BorderStyle.FixedSingle,
        Font = new Font("Segoe UI", 11.5f),
        Margin = new Padding(0, 6, 0, 18),
        RightToLeft = Loc.IsEnglish ? RightToLeft.No : RightToLeft.Yes
    };

    /// <summary>Runs a slow read off the UI thread and shows the rendered text when it is ready.</summary>
    private async Task LoadReport(TextBox box, Func<string> render)
    {
        try
        {
            var result = await Task.Run(render);
            if (!box.IsDisposed) box.Text = result;
        }
        catch (Exception ex)
        {
            if (!box.IsDisposed) box.Text = S.UnableToCompleteTheOperation + ex.Message;
        }
    }

    private void RefreshLiveStats()
    {
        try
        {
            var metrics = services.Metrics.Read();
            if (cpuNumber is { IsDisposed: false }) cpuNumber.Text = $"{metrics.CpuPercent:0}%";
            if (ramNumber is { IsDisposed: false }) ramNumber.Text = $"{metrics.MemoryPercent:0}%";
        }
        catch { }
    }

    /// <summary>
    /// A tray balloon plus a sound, so the end of a session reaches him when the window is
    /// minimised or a game is full screen. It never takes focus away from the game.
    /// </summary>
    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem(S.BackgroundOpenWindow, null, (_, _) =>
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }));
        menu.Items.Add(new ToolStripMenuItem(S.OverlayShow, null, (_, _) => OverlayHost.Current.Toggle()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(S.BackgroundExit, null, (_, _) => Close()));
        return menu;
    }

    private void NotifySession(string title, string body)
    {
        TrayHost.Show(title, body, ToolTipIcon.Warning, 10000);
        try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
    }

    private bool checkingGameExit;
    private bool watchingGames;

    /// <summary>The window side of a game closing: the status line, the overlay and the pages.</summary>
    private void OnGameClosed(string? closed, int remaining)
    {
        SetStatus(remaining > 0
            ? RestoreText.Remaining(remaining)
            : string.IsNullOrWhiteSpace(closed) ? S.GameClosedCPUPriorityAndPower : Loc.Format(S.AutoApplyRestored, closed));
        if (remaining > 0) AppLog.Current.Warn($"session restore left {remaining} settings that could not be put back");
        if (overlayOpenedForGame)
        {
            OverlayHost.Current.Hide();
            overlayOpenedForGame = false;
        }
        sessionStateRefresh?.Invoke();
        profileStateRefresh?.Invoke();
    }

    /// <summary>
    /// The session clock, handled here as well as in the background watcher: a warning a few
    /// minutes before the end, and the automatic stop when the timer runs out.
    /// </summary>
    private void HandleSessionTimer()
    {
        switch (services.SessionTimer.Tick())
        {
            case SessionTimerEvent.Warning:
                NotifySession(S.SessionEndingSoonTitle, S.SessionEndingSoonBody);
                break;
            case SessionTimerEvent.Expired:
                var stop = services.SessionTimer.StopAutomatically;
                NotifySession(S.SessionEndedTitle, stop ? S.SessionEndedAutoBody : S.SessionEndedBody);
                if (!stop) break;
                _ = Task.Run(() =>
                {
                    var remaining = services.SessionTimer.Stop();
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            SetStatus(remaining == 0 ? S.PreviousPerformanceSettingsRestored : RestoreText.Remaining(remaining));
                            sessionStateRefresh?.Invoke();
                        }));
                    }
                    catch { }
                });
                break;
        }
    }

    /// <summary>
    /// Prepares a saved game the moment it starts. It goes through the same session path as one
    /// he starts by hand, so every change is in the journal and is put back when the game closes.
    /// </summary>
    private void WatchSavedGames()
    {
        // Applying a profile runs powercfg, bcdedit, sc.exe and reg and waits on a process, which
        // took seconds on the thread that owns the window: starting a game froze the app at the
        // moment he was watching it. The watcher therefore does its work on a task and only the
        // visible parts come back, exactly as the background watcher does.
        if (watchingGames) return;
        watchingGames = true;
        _ = Task.Run(() =>
        {
            try
            {
                if (services.AutoApply.Poll() is not { } result) return;
                try { BeginInvoke((Action)(() => OnGamePrepared(result))); } catch { }
            }
            catch (Exception error)
            {
                // A profile that could not be applied used to vanish without a word, leaving him
                // with a game that was never prepared and nothing on screen saying why.
                AppLog.Current.Warn("auto-apply failed: " + error.Message);
            }
            finally { watchingGames = false; }
        });
    }

    /// <summary>The window side of a saved game being prepared: the state line, the tray note and the overlay.</summary>
    private void OnGamePrepared(AutoApplyResult result)
    {
        if (IsDisposed) return;
        SetStatus(Loc.Format(S.AutoApplyDone, result.Application));
        NotifySession(S.GameProfiles, Loc.Format(S.AutoApplyDone, result.Application));
        if (result.Profile.ShowOverlay)
        {
            OverlayHost.Current.Show();
            overlayOpenedForGame = true;
        }
        sessionStateRefresh?.Invoke();
        profileStateRefresh?.Invoke();
    }

    private void SetStatus(string message)
    {
        if (statusLabel != null) statusLabel.Text = message;
    }

    private void Error(string detail) => MessageBox.Show(detail, "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Error);

    private void OpenWhatsAppChat()
    {
        try
        {
            var number = services.Settings.WhatsAppNumber;
            if (number.Length < 8)
            {
                if (MessageBox.Show(S.NoWhatsAppNumberIsSavedYet, "GameLagDoctor", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                number = PromptForWhatsAppNumber();
                if (number.Length < 8) return;
                services.Settings.WhatsAppNumber = number;
            }
            Process.Start(new ProcessStartInfo($"https://wa.me/{number}") { UseShellExecute = true });
        }
        catch (Exception ex) { Error(ex.Message); }
    }

    private string PromptForWhatsAppNumber()
    {
        using var dialog = new Form
        {
            Text = S.WhatsAppNumber,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(470, 178),
            BackColor = Dark ? bg : lightBg,
            ForeColor = MainText,
            RightToLeft = Loc.IsEnglish ? RightToLeft.No : RightToLeft.Yes
        };
        var hint = new Label { Text = S.EnterTheNumberWithItsCountry, Bounds = new Rectangle(22, 18, 426, 44), ForeColor = SecondaryText };
        var input = new TextBox { Bounds = new Rectangle(22, 64, 426, 30), Font = new Font("Segoe UI", 11.5f), Text = services.Settings.WhatsAppNumber };
        var ok = new Button { Text = S.Save, DialogResult = DialogResult.OK, Bounds = new Rectangle(272, 116, 176, 42), FlatStyle = FlatStyle.Flat, BackColor = accent, ForeColor = Color.White, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
        var cancel = new Button { Text = S.Cancel, DialogResult = DialogResult.Cancel, Bounds = new Rectangle(88, 116, 176, 42), FlatStyle = FlatStyle.Flat, BackColor = Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248), ForeColor = MainText, Font = new Font("Segoe UI", 10.5f) };
        ok.FlatAppearance.BorderSize = 0;
        cancel.FlatAppearance.BorderSize = 0;
        dialog.Controls.AddRange(new Control[] { hint, input, ok, cancel });
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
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
        var centreY = control.ClientSize.Height / 2;
        TextRenderer.DrawText(g, label, control.Font, new Rectangle(left, 0, textSize.Width + 12, control.ClientSize.Height), control.ForeColor, flags);
        var box = new Rectangle(left + textSize.Width + gap, centreY - iconSize / 2, iconSize, iconSize);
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
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            var inset = Rectangle.Inflate(box, -3, -3);
            g.DrawImage(logo, inset, 0, 0, logo.Width, logo.Height, GraphicsUnit.Pixel, attributes);
        }
        else
        {
            using var pen = new Pen(control.BackColor, 1.8f);
            g.DrawEllipse(pen, Rectangle.Inflate(box, -3, -3));
        }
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
