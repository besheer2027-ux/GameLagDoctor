using System.Diagnostics;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Formatting;
using GameLagDoctor.Models;
using GameLagDoctor.Services;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
    private Label? sessionStateLabel, sessionRemainingLabel, sessionReportLabel;
    private string sessionReport = string.Empty;
    private ComboBox? sessionDurationBox;
    private Label? benchmarkLabel, competitionLabel, pausedLabel;
    private ListView? competitionList;
    private readonly List<LoadItem> competitionItems = new();
    private Button? benchmarkButton;
    private CheckBox? autoStopBox;
    private Button? sessionToggle;
    private Action? sessionStateRefresh;

    /// <summary>The green used for "this is running" on the performance session control.</summary>
    private static readonly Color SessionOnColor = Color.FromArgb(46, 196, 138);

    private void BuildBoost(FlowLayoutPanel body)
    {
        var overclock = Card(S.DeviceSpecificTuningCheck);
        AddParagraph(overclock, S.DeviceDetectionRunsAutomaticallyWhenThis);
        var compatibility = Report(S.DetectingCPUGraphicsAdaptersPlatformAnd, 280);
        Button check = null!;
        check = SecondaryAction(S.CheckAgain, async () =>
        {
            check.Enabled = false;
            try { await LoadReport(compatibility, () => TuningCompatibilityFormatter.Render(services.Hardware.ReadTuningCompatibility())); }
            finally { if (!check.IsDisposed) check.Enabled = true; }
        });
        AddContent(overclock, check);
        AddContent(overclock, compatibility);
        AddContent(overclock, SecondaryAction(S.ViewFullHardwareReport, () => ShowPage("device")));
        body.Controls.Add(overclock);
        _ = LoadReport(compatibility, () => TuningCompatibilityFormatter.Render(services.Hardware.ReadTuningCompatibility()));

        var cores = Card(S.CPUCores);
        AddParagraph(cores, S.WindowsRunsAllCoresOnIts);
        var corePicker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, Font = new Font("Segoe UI", 11), Margin = new Padding(0, 8, 12, 8) };
        corePicker.Items.Add(S.AllCoresWindowsDefault);
        for (var core = 2; core < ProcessorTopology.ActiveLogicalProcessors; core++) corePicker.Items.Add(Loc.Format(S.Cores, core));
        corePicker.SelectedIndex = 0;
        var coreState = new Label { AutoSize = true, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 6, 0, 6) };
        var coreRow = ButtonRow();
        Button coreApply = null!;
        coreApply = Action(S.ApplyCoreSetting, async () =>
        {
            // bcdedit writes the boot store and takes about a second on most machines. On this
            // thread that was a frozen window on the button he had just pressed.
            coreApply.Enabled = false;
            corePicker.Enabled = false;
            SetStatus(S.ApplyingChanges);
            try
            {
                int? wanted = corePicker.SelectedIndex <= 0 ? null : corePicker.SelectedIndex + 1;
                await Task.Run(() => services.Performance.SetCoreLimit(wanted));
                coreState.Text = wanted is int selected
                    ? Loc.Format(S.WindowsWillUseOfCoresAfter, selected, ProcessorTopology.ActiveLogicalProcessors)
                    : Loc.Format(S.WindowsWillGoBackToAll, ProcessorTopology.ActiveLogicalProcessors);
                MessageBox.Show(S.SavedRestartWindowsForTheChange, "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { Error(S.CouldNotChangeTheCoreSetting + ex.Message); }
            finally
            {
                if (!coreApply.IsDisposed) coreApply.Enabled = true;
                if (!corePicker.IsDisposed) corePicker.Enabled = true;
                SetStatus(string.Empty);
            }
        });
        coreRow.Controls.Add(coreApply);
        coreRow.Controls.Add(corePicker);
        // Reading the boot entry means bcdedit /enum, which is a second of work and was done here
        // on the UI thread while the page was being built. The line fills in when the answer comes.
        _ = Task.Run(() =>
        {
            int? limit = null;
            try { limit = services.Performance.CurrentCoreLimit(); } catch { }
            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (coreState.IsDisposed || corePicker.IsDisposed) return;
                    coreState.Text = limit is int limited
                        ? Loc.Format(S.WindowsIsCurrentlyLimitedToOf, limited, ProcessorTopology.ActiveLogicalProcessors)
                        : Loc.Format(S.WindowsIsUsingAllCoresRight, ProcessorTopology.ActiveLogicalProcessors);
                    if (limit is int preset)
                    {
                        var index = preset - 1;
                        if (index >= 0 && index < corePicker.Items.Count && corePicker.SelectedIndex != index)
                            corePicker.SelectedIndex = index;
                    }
                }));
            }
            catch { }
        });
        var stayReady = new CheckBox
        {
            Text = S.KeepEveryCoreReadyWhileI,
            AutoSize = true,
            ForeColor = MainText,
            Font = new Font("Segoe UI", 10.5f),
            Margin = new Padding(0, 8, 0, 8),
            // Driven by the journal, so a restart shows what is actually applied rather than a flag.
            Checked = services.Journal.HasAny(GameLagDoctor.Core.Journal.ChangeKind.ProcessorSetting)
        };
        stayReady.CheckedChanged += async (_, _) =>
        {
            // Three powercfg writes and a journal write: on this thread they froze the window on
            // the checkbox, and on a slow machine they stall everything for a moment.
            if (restoringStayReady) return;
            stayReady.Enabled = false;
            SetStatus(S.ApplyingChanges);
            try
            {
                var wanted = stayReady.Checked;
                await Task.Run(() =>
                {
                    if (wanted) services.Performance.ApplyCpuScheduling();
                    else services.Performance.RestoreCpuSchedulingNow();
                });
                SetStatus(wanted ? S.CoresAreKeptReadyStopRestores : S.CoreParkingReturnedToTheWindows);
            }
            catch (Exception ex)
            {
                restoringStayReady = true;
                try { if (!stayReady.IsDisposed) stayReady.Checked = !stayReady.Checked; }
                finally { restoringStayReady = false; }
                Error(ex.Message);
            }
            finally
            {
                if (!stayReady.IsDisposed) stayReady.Enabled = true;
                SetStatus(string.Empty);
            }
        };
        AddContent(cores, coreRow);
        AddContent(cores, stayReady);
        AddContent(cores, coreState);
        body.Controls.Add(cores);

        var session = Card(S.TemporaryGamePerformanceSession);
        AddParagraph(session, S.SelectARunningGameOrApp);
        AddParagraph(session, S.ThisDoesNotChangeCPUGPU);
        AddParagraph(session, S.OnlyVisibleUserApplicationsAreListed);
        var list = new ListView
        {
            Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 900) - 90),
            Height = 230,
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            GridLines = true,
            HideSelection = false,
            MultiSelect = false,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 10),
            BackColor = Dark ? Color.FromArgb(14, 22, 36) : Color.White,
            ForeColor = MainText,
            Margin = new Padding(4, 8, 10, 4)
        };
        list.Columns.Add(S.RunningApplication, 270);
        list.Columns.Add(S.Memory2, 110);
        list.Columns.Add(S.ProcessID, 100);
        list.Columns.Add(S.Path, 420);
        var row = ButtonRow();
        row.Controls.Add(SecondaryAction(S.RefreshApps, () => RefreshProcessList(list)));
        row.Controls.Add(SecondaryAction(S.CloseCheckedApps, () => CloseCheckedApps(list)));
        row.Controls.Add(Action(S.StartPerformanceSession, () => StartGameSession(list)));
        benchmarkButton = SecondaryAction(S.BenchmarkButton, () => RunBenchmark(list));
        row.Controls.Add(benchmarkButton);
        row.Controls.Add(SecondaryAction(S.StopAndRestore, StopGameSession));

        // The session state, in the same shape as the network page: a green control while it runs,
        // a grey one while it is off, and the same control starts and stops it.
        var sessionStateRow = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 0, 0, 12) };
        sessionStateLabel = new Label { AutoSize = true, Font = new Font("Segoe UI", 12.5f, FontStyle.Bold), Margin = new Padding(0, 9, 16, 0) };
        sessionToggle = MakeButton(string.Empty, () => { }, SessionOnColor, Color.White);
        sessionToggle.AutoSize = true;
        sessionToggle.MinimumSize = new Size(190, 44);
        sessionToggle.Margin = new Padding(0);
        sessionStateRow.Controls.Add(sessionStateLabel);
        sessionStateRow.Controls.Add(sessionToggle);

        void RefreshSessionState()
        {
            if (sessionStateLabel is null || sessionToggle is null) return;
            var active = services.Performance.IsActive;
            sessionStateLabel.Text = active
                ? Loc.Format(S.SessionStateOn, services.Performance.TargetName ?? string.Empty)
                : S.SessionStateOff;
            sessionStateLabel.ForeColor = active ? SessionOnColor : SecondaryText;
            sessionToggle.Text = active ? S.StopAndRestore : S.StartPerformanceSession;
            if (sessionToggle is PillButton pill)
            {
                pill.Primary = active;
                pill.FillTop = active ? ControlPaint.Light(SessionOnColor, 0.16f) : (Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248));
                pill.FillBottom = active ? SessionOnColor : (Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248));
                pill.TextColor = active ? Color.White : MainText;
                pill.OutlineColor = active ? Color.Transparent : (Dark ? Color.FromArgb(46, 62, 86) : Color.FromArgb(214, 224, 238));
            }
            sessionToggle.Invalidate();
        }
        sessionStateRefresh = RefreshSessionState;
        sessionToggle.Click += (_, _) =>
        {
            if (services.Performance.IsActive) StopGameSession();
            else StartGameSession(list);
        };

        AddContent(session, sessionStateRow);

        var timerRow = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 0, 0, 8) };
        timerRow.Controls.Add(new Label { Text = S.SessionLength, AutoSize = true, ForeColor = MainText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 10, 10, 0) });
        sessionDurationBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new Padding(0, 6, 14, 0), Font = new Font("Segoe UI", 10.5f) };
        sessionDurationBox.Items.AddRange(new object[] { S.NoTimer, "30 " + S.MinutesShort, "45 " + S.MinutesShort, "1 " + S.HourShort, "1.5 " + S.HourShort, "2 " + S.HourShort, "3 " + S.HourShort });
        sessionDurationBox.SelectedIndex = 3;
        timerRow.Controls.Add(sessionDurationBox);
        autoStopBox = new CheckBox { Text = S.StopAutomaticallyWhenTheTimerEnds, AutoSize = true, Checked = services.SessionTimer.StopAutomatically, ForeColor = MainText, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 10, 0, 0) };
        autoStopBox.CheckedChanged += (_, _) => services.SessionTimer.StopAutomatically = autoStopBox.Checked;
        timerRow.Controls.Add(autoStopBox);
        AddContent(session, timerRow);

        sessionRemainingLabel = new Label
        {
            Text = "",
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 10)
        };
        AddContent(session, sessionRemainingLabel);
        sessionReportLabel = new Label
        {
            Text = sessionReport,
            Visible = sessionReport.Length > 0,
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 2, 0, 10)
        };
        AddContent(session, sessionReportLabel);

        benchmarkLabel = new Label
        {
            Text = S.BenchmarkIntro,
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 10)
        };
        AddContent(session, benchmarkLabel);
        AddContent(session, list);
        AddContent(session, row);
        body.Controls.Add(session);

        var competition = Card(S.CompetitionTitle);
        AddParagraph(competition, S.CompetitionIntro);
        competitionList = new ListView
        {
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            GridLines = false,
            Height = 190,
            Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 920) - 90),
            BackColor = Dark ? Color.FromArgb(17, 27, 43) : Color.FromArgb(246, 249, 253),
            ForeColor = MainText,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 10.5f),
            Margin = new Padding(0, 4, 0, 10)
        };
        competitionList.Columns.Add(S.CompetitionProcess, 220);
        competitionList.Columns.Add(S.CompetitionCpu, 110);
        competitionList.Columns.Add(S.CompetitionDisk, 140);
        competitionList.Columns.Add(S.CompetitionKind, 220);
        AddContent(competition, competitionList);

        var competitionRow = ButtonRow();
        competitionRow.Controls.Add(SecondaryAction(S.CompetitionRefresh, () => RefreshCompetition()));
        competitionRow.Controls.Add(SecondaryAction(S.CompetitionPause, () => PauseSelectedCompetition()));
        AddContent(competition, competitionRow);

        competitionLabel = new Label { Text = S.CompetitionReading, AutoSize = true, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10), MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0), Margin = new Padding(0, 2, 0, 4) };
        AddContent(competition, competitionLabel);
        pausedLabel = new Label { Text = S.CompetitionNonePaused, AutoSize = true, ForeColor = MainText, Font = new Font("Segoe UI", 10.5f), MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0), Margin = new Padding(0, 0, 0, 8) };
        AddContent(competition, pausedLabel);
        body.Controls.Add(competition);
        RefreshCompetition();
        RefreshSessionState();
        RefreshProcessList(list);
    }

    /// <summary>
    /// Two one-minute windows on the same game: one with the session off, one with it on. The
    /// result is printed with the sample sizes behind it, and "no measurable difference" is a
    /// result, not a failure.
    /// </summary>
    private async void RunBenchmark(ListView list)
    {
        if (benchmarkLabel is null) return;
        if (list.SelectedItems.Count != 1 || list.SelectedItems[0].Tag is not ProcessInfoItem target)
        {
            benchmarkLabel.Text = S.SelectOneGameToMeasure;
            return;
        }

        if (benchmarkButton is not null) benchmarkButton.Enabled = false;
        try
        {
            benchmarkLabel.Text = Loc.Format(S.BenchmarkBaselineStage, SessionBenchmarkService.WindowSeconds);
            var baseline = await Task.Run(() => services.Benchmark.Measure(target.Id, target.Name, CancellationToken.None));

            benchmarkLabel.Text = Loc.Format(S.BenchmarkAfterStage, SessionBenchmarkService.WindowSeconds);
            // The same entry point the Boost button and the watcher use: the session begins before
            // anything is applied, so the measured window is a real session and not a half one.
            // It goes off the UI thread like every other apply: the benchmark window used to start
            // with the window frozen for the length of the apply.
            var duration = SelectedDuration();
            await Task.Run(() => services.Performance.Start(target, preferGpu: true, duration));
            sessionStateRefresh?.Invoke();

            var after = await Task.Run(() => services.Benchmark.Measure(target.Id, target.Name, CancellationToken.None));
            benchmarkLabel.Text = DescribeBenchmark(services.Benchmark.Compare(baseline, after));
        }
        catch (Exception ex)
        {
            benchmarkLabel.Text = Loc.Format(S.BenchmarkFailed, ex.Message);
        }
        finally
        {
            if (benchmarkButton is not null) benchmarkButton.Enabled = true;
            sessionStateRefresh?.Invoke();
        }
    }

    private static string DescribeBenchmark(BenchmarkResult result)
    {
        var baseline = result.Baseline;
        var after = result.After;
        if (!result.Meaningful)
        {
            return Loc.Format(S.BenchmarkNoDifference,
                baseline.AverageFps, after.AverageFps,
                baseline.Frames, after.Frames,
                baseline.OnePercentLowFps, after.OnePercentLowFps);
        }

        var percent = baseline.AverageFps > 0 ? 100.0 * result.FpsDelta / baseline.AverageFps : 0;
        return Loc.Format(S.BenchmarkChange,
            baseline.AverageFps, after.AverageFps, result.FpsDelta, percent,
            baseline.OnePercentLowFps, after.OnePercentLowFps,
            baseline.WorstFrameMs, after.WorstFrameMs,
            baseline.Seconds, after.Seconds);
    }

    /// <summary>Reads what is competing right now, off the UI thread, and lists it with its numbers.</summary>
    private async void RefreshCompetition()
    {
        if (competitionList is null || competitionLabel is null) return;
        competitionLabel.Text = S.CompetitionReading;
        IReadOnlyList<LoadItem> items;
        try
        {
            // One pass. The service takes its own baseline now, so a second sweep here would only
            // repeat a full process enumeration and a WMI service query for the same numbers.
            items = await Task.Run(() => services.Background.Sample());
        }
        catch (Exception ex)
        {
            competitionLabel.Text = ex.Message;
            return;
        }
        if (competitionList.IsDisposed) return;

        competitionItems.Clear();
        competitionItems.AddRange(items);
        competitionList.BeginUpdate();
        competitionList.Items.Clear();
        foreach (var item in items)
        {
            var row = new ListViewItem(item.Name) { Tag = item };
            row.SubItems.Add(Loc.Format(S.CompetitionPercent, item.CpuPercent));
            row.SubItems.Add(Loc.Format(S.CompetitionDiskValue, item.DiskMbPerSecond));
            row.SubItems.Add(item.ServiceName is not null
                ? Loc.Format(S.CompetitionService, item.ServiceName) + (item.Pausable ? string.Empty : " " + S.CompetitionSystemService)
                : S.CompetitionApplication);
            competitionList.Items.Add(row);
        }
        competitionList.EndUpdate();
        competitionLabel.Text = items.Count == 0 ? S.CompetitionNothing : S.CompetitionHint;
        RefreshPausedLabel();
    }

    private bool restoringStayReady;

    private void PauseSelectedCompetition()
    {
        if (competitionList is null) return;
        _ = PauseSelectedCompetitionAsync();
    }

    /// <summary>
    /// Pausing writes the journal and starts a PowerShell child process per service, so it runs on
    /// a task; on the UI thread it froze the window on the button.
    /// </summary>
    private async Task PauseSelectedCompetitionAsync()
    {
        if (competitionList is null) return;
        var rows = competitionList.CheckedItems.Cast<ListViewItem>().ToList();
        var items = rows.Select(row => row.Tag as LoadItem).Where(item => item is not null).Cast<LoadItem>().ToList();
        if (items.Count == 0) return;
        foreach (var row in rows) row.Checked = false;
        SetStatus(S.ApplyingChanges);
        var messages = new List<string>();
        foreach (var item in items)
        {
            try { messages.Add(await Task.Run(() => services.Background.Pause(item).Render())); }
            catch (Exception ex) { messages.Add(ex.Message); }
        }
        if (messages.Count > 0) SetStatus(string.Join(" ", messages));
        else SetStatus(string.Empty);
        RefreshPausedLabel();
    }

    private void RefreshPausedLabel()
    {
        if (pausedLabel is null) return;
        var paused = services.Background.Paused;
        pausedLabel.Text = paused.Count == 0 ? S.CompetitionNonePaused : Loc.Format(S.CompetitionPausedList, string.Join(", ", paused));
    }

    /// <summary>The length picked in the session card, or null for no timer.</summary>
    private TimeSpan? SelectedDuration()
    {
        var index = sessionDurationBox?.SelectedIndex ?? 0;
        return index switch
        {
            1 => TimeSpan.FromMinutes(30),
            2 => TimeSpan.FromMinutes(45),
            3 => TimeSpan.FromHours(1),
            4 => TimeSpan.FromMinutes(90),
            5 => TimeSpan.FromHours(2),
            6 => TimeSpan.FromHours(3),
            _ => null
        };
    }

    /// <summary>
    /// The countdown on this page. The warning and the automatic stop are handled by the session
    /// clock service, so they happen whether this page is open or the app is in the background.
    /// </summary>
    private void UpdateSessionTimer()
    {
        if (sessionRemainingLabel is not { IsDisposed: false }) return;
        var remaining = services.Performance.Remaining;
        sessionRemainingLabel.Text = services.Performance.IsActive
            ? remaining is TimeSpan left
                ? Loc.Format(S.SessionTimeLeft, FormatClock(left < TimeSpan.Zero ? TimeSpan.Zero : left))
                : S.SessionNoTimer
            : string.Empty;
    }

    private async void StartGameSession(ListView list)
    {
        if (list.SelectedItems.Count != 1 || list.SelectedItems[0].Tag is not ProcessInfoItem target)
        {
            Error(S.SelectExactlyOneVisibleRunningApp);
            return;
        }
        if (MessageBox.Show(Loc.Format(S.StartATemporaryPerformanceSessionFor, target.Name), "GameLagDoctor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        try
        {
            var checkedEntries = list.CheckedItems.Cast<ListViewItem>()
                .Select(item => item.Tag as ProcessInfoItem)
                .Where(item => item is not null && item.Id != target.Id)
                .Cast<ProcessInfoItem>()
                .ToList();
            if (checkedEntries.Count > 0)
            {
                var names = string.Join(Environment.NewLine, checkedEntries.Select(entry => "• " + entry.Label));
                var confirmClose = Loc.Format(S.TheseCheckedAppsWillBeClosed, names);
                if (MessageBox.Show(confirmClose, "GameLagDoctor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                await CloseProcessesAsync(checkedEntries);
            }

            // Around twenty-five processes are launched by a session start; on the UI thread that
            // froze the window for seconds, so it runs on a task and the window reports progress.
            var duration = SelectedDuration();
            if (sessionToggle is { IsDisposed: false }) sessionToggle.Enabled = false;
            SetStatus(S.SessionStarting);
            var results = await Task.Run(() => services.Performance.Start(target, preferGpu: true, duration));
            SetStatus(Loc.Format(S.PerformanceSessionActive, target.Name));
            sessionStateRefresh?.Invoke();
            var report = string.Join(Environment.NewLine, results.Select(message => message.Render()));
            if (services.Performance.LastMaximumPerformance is { } maximum)
            {
                report += Environment.NewLine + Environment.NewLine + Loc.Format(S.MaximumPerformanceSummary, maximum.Applied.Count, maximum.Total);
                if (maximum.Applied.Count > 0) report += Environment.NewLine + string.Join(" · ", maximum.Applied.Select(key => Loc.T(key)));
                if (maximum.Skipped.Count > 0) report += Environment.NewLine + Loc.Format(S.MaximumPerformanceSkipped, string.Join(" · ", maximum.Skipped.Select(key => Loc.T(key))));
            }
            // Not a modal dialog: it used to land on top of the game he had just started.
            sessionReport = report;
            if (sessionReportLabel is { IsDisposed: false })
            {
                sessionReportLabel.Text = report;
                sessionReportLabel.Visible = true;
            }
            TrayHost.Show(S.GamePerformance, Loc.Format(S.PerformanceSessionActive, target.Name));
        }
        catch (Exception ex) { Error(ex.Message); }
        finally { if (sessionToggle is { IsDisposed: false }) sessionToggle.Enabled = true; }
        sessionStateRefresh?.Invoke();
    }

    private async void StopGameSession()
    {
        try
        {
            services.Performance.SetTimer(null);
            // A restore runs powercfg, bcdedit and reg and waits on a process exit, so it goes off
            // the UI thread as well.
            if (sessionToggle is { IsDisposed: false }) sessionToggle.Enabled = false;
            var remaining = await Task.Run(() => services.Performance.Restore());
            SetStatus(remaining == 0 ? S.PreviousPerformanceSettingsRestored : RestoreText.Remaining(remaining));
            if (remaining > 0) AppLog.Current.Warn($"stop session: {remaining} settings could not be put back and stay in the journal");
        }
        catch (Exception ex) { Error(ex.Message); }
        finally { if (sessionToggle is { IsDisposed: false }) sessionToggle.Enabled = true; }
        sessionStateRefresh?.Invoke();
    }

    /// <summary>
    /// Runs off the UI thread: reading every process name, path and working set means opening a
    /// module handle per process, which on a busy machine takes seconds and froze the window on
    /// the way into this page.
    /// </summary>
    private async void RefreshProcessList(ListView list)
    {
        if (list.IsDisposed) return;
        list.BeginUpdate();
        list.Items.Clear();
        list.Items.Add(new ListViewItem(S.ReadingRunningApps));
        list.EndUpdate();

        IReadOnlyList<ProcessInfoItem> apps;
        try
        {
            apps = await Task.Run(() => services.ProcessCatalog.GetRunningUserProcesses());
        }
        catch (Exception ex)
        {
            if (list.IsDisposed) return;
            list.Items.Clear();
            list.Items.Add(new ListViewItem(ex.Message));
            return;
        }
        if (list.IsDisposed) return;

        list.BeginUpdate();
        list.Items.Clear();
        foreach (var info in apps)
        {
            var item = new ListViewItem(info.Label) { Tag = info, ToolTipText = info.Path };
            item.SubItems.Add($"{info.MemoryMb:0} MB");
            item.SubItems.Add(info.Id.ToString());
            item.SubItems.Add(info.Path ?? S.PathUnavailable);
            list.Items.Add(item);
        }
        if (list.Items.Count > 0) list.Items[0].Selected = true;
        list.EndUpdate();
    }

    private async void CloseCheckedApps(ListView list)
    {
        var entries = list.CheckedItems.Cast<ListViewItem>()
            .Select(item => item.Tag as ProcessInfoItem)
            .Where(item => item is not null)
            .Cast<ProcessInfoItem>()
            .ToList();
        if (entries.Count == 0)
        {
            Error(S.CheckAtLeastOneApplicationTo);
            return;
        }
        await CloseProcessesAsync(entries);
        RefreshProcessList(list);
    }

    /// <summary>
    /// Closing asks each app to exit and then waits up to eight seconds for it. On the UI thread
    /// that froze the window for every app that was ticked, so the waiting runs on a task and only
    /// the report comes back to the window.
    /// </summary>
    private async Task<bool> CloseProcessesAsync(IReadOnlyCollection<ProcessInfoItem> entries)
    {
        SetStatus(S.ClosingCheckedApps);
        IReadOnlyList<string> failures;
        try { failures = await Task.Run(() => services.ProcessCatalog.Close(entries)); }
        catch (Exception ex) { failures = new[] { ex.Message }; }
        if (failures.Count > 0)
            MessageBox.Show(S.SomeApplicationsCouldNotBeClosed + string.Join("\r\n", failures), "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
        SetStatus(string.Empty);
        return failures.Count == 0;
    }
}
