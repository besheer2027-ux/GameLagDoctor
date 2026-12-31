using GameLagDoctor.Core;
using GameLagDoctor.Models;
using GameLagDoctor.Services;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
    private ListView? profileList;
    private ComboBox? profileLengthBox;
    private Label? profileCountLabel, overlayStateLabel, overlayPositionLabel, backgroundStateLabel;
    private Button? overlayToggleButton, overlayLockButton;
    private CheckBox? startWithWindowsBox;
    private Action? profileStateRefresh;
    private bool refreshingProfiles;

    /// <summary>The last answer from the background process pass, so a redraw never asks Windows anything.</summary>
    private readonly Dictionary<string, bool> runningProfiles = new(StringComparer.Ordinal);
    private bool checkingRunningProfiles;
    private bool readingStartupState;
    private DateTime startupStateReadAt = DateTime.MinValue;
    private System.Windows.Forms.Timer? profileWatch;

    private void BuildProfiles(FlowLayoutPanel body)
    {
        var games = Card(S.ProfilesCardTitle);
        AddParagraph(games, S.ProfilesIntro);
        AddParagraph(games, S.AutoApplyMasterIntro);

        var master = new CheckBox
        {
            Text = S.AutoApplyMaster,
            AutoSize = true,
            Checked = services.Profiles.AutoApply,
            ForeColor = MainText,
            Font = new Font("Segoe UI", 10.5f),
            Margin = new Padding(0, 2, 0, 12)
        };
        master.CheckedChanged += (_, _) =>
        {
            services.Profiles.AutoApply = master.Checked;
            SetStatus(master.Checked ? S.AutoApplyMaster : S.AutoApplyOff);
            RefreshProfilesPage();
        };
        AddContent(games, master);

        profileList = new ListView
        {
            Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 920) - 90),
            Height = 210,
            View = View.Details,
            FullRowSelect = true,
            GridLines = false,
            HideSelection = false,
            MultiSelect = false,
            Font = new Font("Segoe UI", 10),
            BackColor = Dark ? Color.FromArgb(17, 27, 43) : Color.FromArgb(246, 249, 253),
            ForeColor = MainText,
            BorderStyle = BorderStyle.None,
            Margin = new Padding(0, 4, 0, 10)
        };
        profileList.Columns.Add(S.ProfileColumnGame, 200);
        profileList.Columns.Add(S.ProfileColumnExecutable, 330);
        profileList.Columns.Add(S.ProfileColumnAutoApply, 110);
        profileList.Columns.Add(S.ProfileColumnOverlay, 100);
        profileList.Columns.Add(S.ProfileColumnState, 120);
        profileList.SelectedIndexChanged += (_, _) =>
        {
            if (profileLengthBox is null) return;
            refreshingProfiles = true;
            try { profileLengthBox.SelectedIndex = LengthIndex(SelectedProfile()?.SessionMinutes); }
            finally { refreshingProfiles = false; }
        };
        AddContent(games, profileList);

        var row = ButtonRow();
        row.Controls.Add(Action(S.AddRunningApp, AddRunningGame));
        row.Controls.Add(SecondaryAction(S.ToggleAutoApply, ToggleSelectedAutoApply));
        row.Controls.Add(SecondaryAction(S.ToggleOverlay, ToggleSelectedOverlay));
        row.Controls.Add(SecondaryAction(S.RemoveProfile, RemoveSelectedProfile));
        row.Controls.Add(SecondaryAction(S.RefreshApps, RefreshProfilesPage));
        AddContent(games, row);

        var lengthRow = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 0, 0, 6) };
        lengthRow.Controls.Add(new Label { Text = S.ProfileSessionLength, AutoSize = true, ForeColor = MainText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 10, 10, 0) });
        profileLengthBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 6, 0, 0) };
        profileLengthBox.Items.AddRange(new object[] { S.NoTimer, "30 " + S.MinutesShort, "45 " + S.MinutesShort, "1 " + S.HourShort, "1.5 " + S.HourShort, "2 " + S.HourShort, "3 " + S.HourShort });
        profileLengthBox.SelectedIndex = 0;
        profileLengthBox.SelectedIndexChanged += (_, _) => ApplyProfileSessionLength();
        lengthRow.Controls.Add(profileLengthBox);
        AddContent(games, lengthRow);

        profileCountLabel = new Label
        {
            Text = string.Empty,
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 4, 0, 4)
        };
        AddContent(games, profileCountLabel);
        body.Controls.Add(games);

        body.Controls.Add(BuildOverlayCard());
        body.Controls.Add(BuildBackgroundCard());

        profileStateRefresh = ShowProfilesPage;
        ShowProfilesPage();
        StartProfileWatch();
    }

    private TableLayoutPanel BuildOverlayCard()
    {
        var overlay = Card(S.OverlayCardTitle);
        AddParagraph(overlay, S.OverlayIntro);

        var stateRow = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 0, 0, 8) };
        overlayStateLabel = new Label { AutoSize = true, Font = new Font("Segoe UI", 12.5f, FontStyle.Bold), Margin = new Padding(0, 9, 16, 0) };
        overlayToggleButton = MakeButton(string.Empty, () =>
        {
            OverlayHost.Current.Toggle();
            RefreshProfilesPage();
        }, SessionOnColor, Color.White);
        overlayToggleButton.AutoSize = true;
        overlayToggleButton.MinimumSize = new Size(190, 44);
        overlayToggleButton.Margin = new Padding(0);
        stateRow.Controls.Add(overlayStateLabel);
        stateRow.Controls.Add(overlayToggleButton);
        AddContent(overlay, stateRow);

        AddParagraph(overlay, S.OverlayHotkeyLine);
        if (!OverlayHost.Current.HotkeysRegistered)
            AddParagraph(overlay, S.OverlayHotkeysTaken);
        AddParagraph(overlay, S.OverlayLimitation);

        AddContent(overlay, new Label { Text = S.OverlayNumbers, AutoSize = true, ForeColor = MainText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 2, 0, 6) });
        var metricsRow = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 0, 0, 10) };
        var settings = OverlayHost.Current.Settings;
        CheckBox MetricBox(string title, bool value, Action<bool> apply)
        {
            var box = new CheckBox { Text = title, AutoSize = true, Checked = value, ForeColor = MainText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 0, 22, 0) };
            box.CheckedChanged += (_, _) => { apply(box.Checked); OverlayHost.Current.ApplyMetrics(); };
            return box;
        }
        metricsRow.Controls.Add(MetricBox(S.OverlayFpsLabel, settings.ShowFps, value => settings.ShowFps = value));
        metricsRow.Controls.Add(MetricBox(S.OverlayOnePercentLow, settings.ShowOnePercentLow, value => settings.ShowOnePercentLow = value));
        metricsRow.Controls.Add(MetricBox(S.OverlayFrameTime, settings.ShowFrameTime, value => settings.ShowFrameTime = value));
        metricsRow.Controls.Add(MetricBox(S.OverlayWorstFrame, settings.ShowWorstFrame, value => settings.ShowWorstFrame = value));
        AddContent(overlay, metricsRow);

        var sizeRow = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 0, 0, 10) };
        sizeRow.Controls.Add(new Label { Text = S.OverlaySize, AutoSize = true, ForeColor = MainText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 10, 10, 0) });
        var sizeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 6, 18, 0) };
        sizeBox.Items.AddRange(new object[] { S.OverlaySizeSmall, S.OverlaySizeMedium, S.OverlaySizeLarge });
        sizeBox.SelectedIndex = settings.Scale <= 0.85f ? 0 : settings.Scale >= 1.25f ? 2 : 1;
        sizeBox.SelectedIndexChanged += (_, _) => OverlayHost.Current.ApplyScale(sizeBox.SelectedIndex switch { 0 => 0.8f, 2 => 1.4f, _ => 1.0f });
        sizeRow.Controls.Add(sizeBox);

        sizeRow.Controls.Add(new Label { Text = S.OverlayBackground, AutoSize = true, ForeColor = MainText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 10, 10, 0) });
        var opacityBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 6, 0, 0) };
        opacityBox.Items.AddRange(new object[] { S.OverlayOpacityLight, S.OverlayOpacityMedium, S.OverlayOpacitySolid });
        opacityBox.SelectedIndex = settings.OpacityPercent <= 60 ? 0 : settings.OpacityPercent >= 100 ? 2 : 1;
        opacityBox.SelectedIndexChanged += (_, _) => OverlayHost.Current.ApplyOpacity(opacityBox.SelectedIndex switch { 0 => 55, 2 => 100, _ => 88 });
        sizeRow.Controls.Add(opacityBox);
        AddContent(overlay, sizeRow);

        var lockRow = ButtonRow();
        overlayLockButton = SecondaryAction(S.OverlayLockAction, () =>
        {
            OverlayHost.Current.ToggleLock();
            RefreshProfilesPage();
        });
        lockRow.Controls.Add(overlayLockButton);
        AddContent(overlay, lockRow);

        overlayPositionLabel = new Label
        {
            Text = string.Empty,
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 6)
        };
        AddContent(overlay, overlayPositionLabel);
        AddParagraph(overlay, S.OverlayMetricsHint);
        return overlay;
    }

    private TableLayoutPanel BuildBackgroundCard()
    {
        var background = Card(S.BackgroundCardTitle);
        AddParagraph(background, S.BackgroundIntro);
        AddParagraph(background, S.BackgroundNotAService);

        startWithWindowsBox = new CheckBox
        {
            Text = S.BackgroundStart,
            AutoSize = true,
            // Never the live answer here: asking Windows means starting schtasks, and this runs while
            // the page is being built on the UI thread. The last answer is shown, and the refresh at
            // the end of RefreshProfilesPage fills it in on a task, which is what the rest of the page
            // already does.
            Checked = services.Startup.KnownRegistered ?? false,
            ForeColor = MainText,
            Font = new Font("Segoe UI", 10.5f),
            Margin = new Padding(0, 2, 0, 8)
        };
        startWithWindowsBox.CheckedChanged += (_, _) => ToggleStartWithWindows(startWithWindowsBox.Checked);
        AddContent(background, startWithWindowsBox);

        backgroundStateLabel = new Label
        {
            Text = string.Empty,
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 4)
        };
        AddContent(background, backgroundStateLabel);
        return background;
    }

    private async void ToggleStartWithWindows(bool wanted)
    {
        if (refreshingProfiles) return;
        try
        {
            // schtasks is started here, and it can take seconds: off the UI thread, then reported.
            if (startWithWindowsBox is { IsDisposed: false }) startWithWindowsBox.Enabled = false;
            SetStatus(S.ApplyingChanges);
            var (success, error) = await Task.Run(() =>
            {
                var ok = wanted ? services.Startup.Register(out var message) : services.Startup.Unregister(out message);
                return (ok, message);
            });
            if (!success)
            {
                Error(Loc.Format(S.BackgroundRegisterFailed, error ?? string.Empty));
                refreshingProfiles = true;
                try { if (startWithWindowsBox is not null) startWithWindowsBox.Checked = services.Startup.KnownRegistered ?? false; }
                finally { refreshingProfiles = false; }
            }
            else SetStatus(wanted ? S.BackgroundRegistered : S.BackgroundNotRegistered);
        }
        catch (Exception ex) { Error(ex.Message); }
        finally { if (startWithWindowsBox is { IsDisposed: false }) startWithWindowsBox.Enabled = true; }
        RefreshProfilesPage();
        // Register and Unregister threw the cached answer away, so it is asked again on a task
        // rather than here: schtasks on this thread is what froze the window on this checkbox.
        RefreshStartupState(force: true);
    }

    /// <summary>Redraws the list and every state line on the page from what is actually true now.</summary>
    private void RefreshProfilesPage()
    {
        if (refreshingProfiles) return;
        refreshingProfiles = true;
        try
        {
            if (profileList is not null)
            {
                var selected = (profileList.SelectedItems.Count == 1 ? profileList.SelectedItems[0].Tag as GameProfile : null)?.Id;
                profileList.BeginUpdate();
                profileList.Items.Clear();
                foreach (var profile in services.Profiles.Profiles)
                {
                    var running = runningProfiles.TryGetValue(profile.Id, out var knownRunning) && knownRunning;
                    var item = new ListViewItem(profile.Name) { Tag = profile };
                    item.SubItems.Add(string.IsNullOrWhiteSpace(profile.ExecutablePath) ? profile.MatchName : profile.ExecutablePath);
                    item.SubItems.Add(profile.AutoApply ? S.ProfileOn : S.ProfileOff);
                    item.SubItems.Add(profile.ShowOverlay ? S.ProfileOn : S.ProfileOff);
                    item.SubItems.Add(running ? S.ProfileStateRunning : S.ProfileStateNotRunning);
                    if (running) item.ForeColor = SessionOnColor;
                    if (selected is not null && profile.Id == selected) item.Selected = true;
                    profileList.Items.Add(item);
                }
                profileList.EndUpdate();
            }

            if (profileLengthBox is not null)
            {
                var current = SelectedProfile();
                profileLengthBox.SelectedIndex = LengthIndex(current?.SessionMinutes);
            }

            if (profileCountLabel is not null)
                profileCountLabel.Text = services.Profiles.Profiles.Count == 0
                    ? S.ProfilesEmpty
                    : Loc.Format(S.ProfileCount, services.Profiles.Profiles.Count);

            var overlay = OverlayHost.Current;
            if (overlayStateLabel is not null)
            {
                overlayStateLabel.Text = overlay.IsVisible ? S.OverlayOn : S.OverlayOff;
                overlayStateLabel.ForeColor = overlay.IsVisible ? SessionOnColor : SecondaryText;
            }
            if (overlayToggleButton is not null)
            {
                overlayToggleButton.Text = overlay.IsVisible ? S.OverlayHide : S.OverlayShow;
                if (overlayToggleButton is PillButton pill)
                {
                    pill.Primary = overlay.IsVisible;
                    pill.FillTop = overlay.IsVisible ? ControlPaint.Light(SessionOnColor, 0.16f) : (Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248));
                    pill.FillBottom = overlay.IsVisible ? SessionOnColor : (Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248));
                    pill.TextColor = overlay.IsVisible ? Color.White : MainText;
                    pill.OutlineColor = overlay.IsVisible ? Color.Transparent : (Dark ? Color.FromArgb(46, 62, 86) : Color.FromArgb(214, 224, 238));
                }
                overlayToggleButton.Invalidate();
            }
            if (overlayLockButton is not null)
                overlayLockButton.Text = overlay.Settings.Locked ? S.OverlayLockAction : S.OverlayUnlockAction;
            if (overlayPositionLabel is not null)
            {
                overlayPositionLabel.Text = overlay.Settings.Locked
                    ? Loc.Format(S.OverlayPosition, overlay.CurrentScreen ?? "-", overlay.Settings.X, overlay.Settings.Y)
                    : S.OverlayUnlocked;
            }

            // Nothing here starts schtasks: the page shows the last answer Windows gave and a task
            // refreshes it. The first build of this page used to wait on schtasks on the UI thread.
            var registered = services.Startup.KnownRegistered;
            if (registered is bool known)
            {
                if (startWithWindowsBox is not null) startWithWindowsBox.Checked = known;
                if (backgroundStateLabel is not null)
                    backgroundStateLabel.Text = known ? S.BackgroundRegistered : S.BackgroundNotRegistered;
            }
        }
        finally { refreshingProfiles = false; }
    }

    /// <summary>
    /// Everything the page shows, from what is already known, so a click redraws and returns.
    /// The two things that have to ask Windows - which saved games are running, and whether the
    /// start-with-Windows task exists - run on their own tasks and call back when they have an
    /// answer.
    /// </summary>
    private void ShowProfilesPage()
    {
        RefreshProfilesPage();
        RefreshRunningState();
        RefreshStartupState(force: false);
    }

    /// <summary>Keeps the running column honest while the page is open, without polling from a click.</summary>
    private void StartProfileWatch()
    {
        if (profileWatch is not null) return;
        profileWatch = new System.Windows.Forms.Timer { Interval = 5000 };
        profileWatch.Tick += (_, _) =>
        {
            if (IsDisposed || currentPage != "profiles") return;
            RefreshRunningState();
        };
        profileWatch.Start();
    }

    /// <summary>
    /// One pass over the process list, on a task, and the list is redrawn from the answer. Asking
    /// per row opened every process once per saved game on the thread that draws the window.
    /// </summary>
    private void RefreshRunningState()
    {
        if (checkingRunningProfiles || IsDisposed) return;
        checkingRunningProfiles = true;
        _ = Task.Run(() =>
        {
            IReadOnlyDictionary<string, bool> states;
            try { states = services.Profiles.RunningStates(); }
            catch { states = new Dictionary<string, bool>(); }
            try
            {
                BeginInvoke((Action)(() =>
                {
                    runningProfiles.Clear();
                    foreach (var pair in states) runningProfiles[pair.Key] = pair.Value;
                    checkingRunningProfiles = false;
                    RefreshProfilesPage();
                }));
            }
            catch { checkingRunningProfiles = false; }
        });
    }

    /// <summary>
    /// Asks Windows whether the start-with-Windows task exists, on a task and at most once every
    /// half minute. It used to be asked on every redraw of this page, so every click here started
    /// Task Scheduler, and the answer that came back redrew the page and asked again.
    /// </summary>
    private void RefreshStartupState(bool force)
    {
        if (readingStartupState || IsDisposed) return;
        if (!force && DateTime.UtcNow - startupStateReadAt < TimeSpan.FromSeconds(30)) return;
        readingStartupState = true;
        _ = Task.Run(() =>
        {
            bool registered;
            try { registered = services.Startup.RefreshNow(); }
            catch { registered = services.Startup.KnownRegistered ?? false; }
            try
            {
                BeginInvoke((Action)(() =>
                {
                    readingStartupState = false;
                    startupStateReadAt = DateTime.UtcNow;
                    if (refreshingProfiles) return;
                    refreshingProfiles = true;
                    try
                    {
                        if (startWithWindowsBox is { IsDisposed: false }) startWithWindowsBox.Checked = registered;
                        if (backgroundStateLabel is { IsDisposed: false })
                            backgroundStateLabel.Text = registered ? S.BackgroundRegistered : S.BackgroundNotRegistered;
                    }
                    finally { refreshingProfiles = false; }
                }));
            }
            catch { readingStartupState = false; }
        });
    }

    private GameProfile? SelectedProfile()
    {
        if (profileList is null || profileList.SelectedItems.Count != 1) return null;
        return profileList.SelectedItems[0].Tag as GameProfile;
    }

    /// <summary>Stores the session length on the selected game, so auto-apply knows when to stop.</summary>
    private void ApplyProfileSessionLength()
    {
        if (refreshingProfiles || profileLengthBox is null) return;
        if (SelectedProfile() is not { } profile) return;
        int? minutes = profileLengthBox.SelectedIndex switch
        {
            1 => 30,
            2 => 45,
            3 => 60,
            4 => 90,
            5 => 120,
            6 => 180,
            _ => null
        };
        services.Profiles.Update(profile with { SessionMinutes = minutes });
        SetStatus(minutes is int value ? Loc.Format(S.ProfileSessionSaved, value) : S.ProfileSessionNone);
        RefreshProfilesPage();
    }

    private static int LengthIndex(int? minutes) => minutes switch
    {
        null => 0,
        <= 30 => 1,
        <= 45 => 2,
        <= 60 => 3,
        <= 90 => 4,
        <= 120 => 5,
        _ => 6
    };

    private void ToggleSelectedAutoApply()
    {
        if (SelectedProfile() is not { } profile) { SetStatus(S.ProfileSelectOne); return; }
        services.Profiles.Update(profile with { AutoApply = !profile.AutoApply });
        SetStatus(profile.AutoApply ? S.ProfileAutoApplyOff : S.ProfileAutoApplyOn);
        RefreshProfilesPage();
    }

    private void ToggleSelectedOverlay()
    {
        if (SelectedProfile() is not { } profile) { SetStatus(S.ProfileSelectOne); return; }
        services.Profiles.Update(profile with { ShowOverlay = !profile.ShowOverlay });
        SetStatus(profile.ShowOverlay ? S.ProfileOverlayOff : S.ProfileOverlayOn);
        RefreshProfilesPage();
    }

    private void RemoveSelectedProfile()
    {
        if (SelectedProfile() is not { } profile) { SetStatus(S.ProfileSelectOne); return; }
        services.Profiles.Remove(profile.Id);
        SetStatus(Loc.Format(S.ProfileRemovedMessage, profile.Name));
        RefreshProfilesPage();
        RefreshRunningState();
    }

    private void AddRunningGame()
    {
        if (PromptForGame() is not { } app) return;
        var profile = services.Profiles.Add(app);
        SetStatus(Loc.Format(S.ProfileSaved, profile.Name));
        RefreshProfilesPage();
        RefreshRunningState();
    }

    /// <summary>The picker: the same visible user apps the performance session offers, read off the UI thread.</summary>
    private ProcessInfoItem? PromptForGame()
    {
        using var dialog = new Form
        {
            Text = S.ChooseGameToAdd,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(680, 470),
            BackColor = Dark ? bg : lightBg,
            ForeColor = MainText,
            Font = new Font("Segoe UI", 10.5f)
        };
        var list = new ListView
        {
            Bounds = new Rectangle(18, 18, 644, 360),
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            Font = new Font("Segoe UI", 10),
            BackColor = Dark ? Color.FromArgb(14, 22, 36) : Color.White,
            ForeColor = MainText
        };
        list.Columns.Add(S.ProfileColumnGame, 220);
        list.Columns.Add(S.Path, 400);
        // Says what it is doing until the list arrives, instead of claiming there is nothing to pick.
        var hint = new Label { Text = S.ReadingRunningApps, Bounds = new Rectangle(18, 388, 460, 50), ForeColor = SecondaryText, AutoSize = false };
        var ok = new Button { Text = S.Save, DialogResult = DialogResult.OK, Bounds = new Rectangle(470, 400, 90, 40), FlatStyle = FlatStyle.Flat, BackColor = accent, ForeColor = Color.White, Font = new Font("Segoe UI", 10, FontStyle.Bold), Enabled = false };
        var cancel = new Button { Text = S.Cancel, DialogResult = DialogResult.Cancel, Bounds = new Rectangle(572, 400, 90, 40), FlatStyle = FlatStyle.Flat, BackColor = Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248), ForeColor = MainText };
        ok.FlatAppearance.BorderSize = 0;
        cancel.FlatAppearance.BorderSize = 0;
        dialog.Controls.AddRange(new Control[] { list, hint, ok, cancel });
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        list.SelectedIndexChanged += (_, _) => ok.Enabled = list.SelectedItems.Count == 1;

        dialog.Shown += async (_, _) =>
        {
            try
            {
                var apps = await Task.Run(() => services.ProcessCatalog.GetRunningUserProcesses());
                if (dialog.IsDisposed || list.IsDisposed) return;
                foreach (var app in apps)
                {
                    var item = new ListViewItem(app.Name) { Tag = app };
                    item.SubItems.Add(app.Path ?? string.Empty);
                    list.Items.Add(item);
                }
                hint.Text = apps.Count == 0 ? S.NoRunningAppsFound : string.Empty;
            }
            catch { }
        };

        if (dialog.ShowDialog(this) != DialogResult.OK || list.SelectedItems.Count != 1) return null;
        return list.SelectedItems[0].Tag as ProcessInfoItem;
    }
}
