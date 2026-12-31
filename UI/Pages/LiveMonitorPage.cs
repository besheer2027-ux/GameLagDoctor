using GameLagDoctor.Core;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;
using GameLagDoctor.Services;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
    private Label? captureStateLabel;
    private Button? captureToggle;
    private Label? captureStatusLabel, fpsValue, fpsFoot, onePercentValue, pointOnePercentValue, averageValue, bottleneckValue, gpuNoteLabel;
    private Label? displayLabel, chartCaption, framesLabel, worstValue, bottleneckContext;
    private Label? machineCaptureLabel, machineCpuLabel, machineMemoryLabel;
    private FrametimeChart? frametimeChart;
    private Action? liveMonitorRefresh;
    private bool? lastCaptureState;
    private DisplayRefreshInfo? displayReading;
    private bool readingDisplay;
    private DateTime displayReadAt = DateTime.MinValue;

    private void BuildLiveMonitor(FlowLayoutPanel body)
    {
        var machine = Card(S.MachineNowTitle);
        AddParagraph(machine, S.MachineNowIntro);
        machineCaptureLabel = new Label
        {
            Text = "",
            AutoSize = true,
            Font = new Font("Segoe UI", 12, FontStyle.Bold),
            ForeColor = MainText,
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 2, 0, 8)
        };
        AddContent(machine, machineCaptureLabel);
        machineCpuLabel = new Label
        {
            Text = "",
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 6)
        };
        AddContent(machine, machineCpuLabel);
        machineMemoryLabel = new Label
        {
            Text = "",
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 10)
        };
        AddContent(machine, machineMemoryLabel);
        body.Controls.Add(machine);

        var capture = Card(S.FrameCaptureCardTitle);
        AddParagraph(capture, S.FrameCaptureIntro);

        var stateRow = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 0, 0, 10) };
        captureStateLabel = new Label { AutoSize = true, Font = new Font("Segoe UI", 12.5f, FontStyle.Bold), Margin = new Padding(0, 9, 16, 0) };
        captureToggle = MakeButton(string.Empty, () => { }, SessionOnColor, Color.White);
        captureToggle.AutoSize = true;
        captureToggle.MinimumSize = new Size(190, 44);
        captureToggle.Margin = new Padding(0);
        captureToggle.Click += (_, _) => ToggleCapture();
        stateRow.Controls.Add(captureStateLabel);
        stateRow.Controls.Add(captureToggle);
        AddContent(capture, stateRow);

        displayLabel = new Label
        {
            Text = "",
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 6)
        };
        AddContent(capture, displayLabel);

        framesLabel = new Label
        {
            Text = "",
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 6)
        };
        AddContent(capture, framesLabel);

        captureStatusLabel = new Label
        {
            Text = "",
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 12)
        };
        AddContent(capture, captureStatusLabel);

        var metrics = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowOnly,
            Width = Math.Max(560, (pageHost?.ClientSize.Width ?? 920) - 90),
            ColumnCount = 5,
            RowCount = 1,
            BackColor = CardColor,
            Margin = new Padding(0, 6, 0, 14),
            Padding = new Padding(0)
        };
        for (var index = 0; index < 5; index++) metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
        fpsValue = MetricValue();
        onePercentValue = MetricValue();
        pointOnePercentValue = MetricValue();
        averageValue = MetricValue();
        worstValue = MetricValue();
        fpsFoot = MetricFoot(string.Empty);
        // No glyphs on these five: they were the same symbol-font characters as the overview's, and
        // icons live in one place now - the sidebar and the three overview cards - instead of
        // half-converted.
        metrics.Controls.Add(Metric(S.FpsMetric, fpsValue, fpsFoot), 0, 0);
        metrics.Controls.Add(Metric(S.OnePercentLowMetric, onePercentValue, ""), 1, 0);
        metrics.Controls.Add(Metric(S.PointOnePercentLowMetric, pointOnePercentValue, ""), 2, 0);
        metrics.Controls.Add(Metric(S.AverageFrameTimeMetric, averageValue, ""), 3, 0);
        metrics.Controls.Add(Metric(S.WorstFrameMetric, worstValue, ""), 4, 0);
        AddContent(capture, metrics);

        frametimeChart = new FrametimeChart
        {
            Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 920) - 96),
            Height = 150,
            Margin = new Padding(0, 4, 0, 8),
            Accent = accent,
            GridColor = Dark ? Color.FromArgb(32, 46, 66) : Color.FromArgb(224, 232, 243),
            ReferenceColor = Dark ? Color.FromArgb(120, 200, 170, 90) : Color.FromArgb(140, 190, 150, 60)
        };
        AddContent(capture, frametimeChart);
        chartCaption = new Label
        {
            Text = "",
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 3, 0, 16)
        };
        AddContent(capture, chartCaption);
        body.Controls.Add(capture);

        var bottleneck = Card(S.BottleneckTitle);
        AddParagraph(bottleneck, S.BottleneckIntro);
        bottleneckValue = new Label
        {
            Text = "",
            AutoSize = true,
            ForeColor = MainText,
            Font = new Font("Segoe UI", 12, FontStyle.Bold),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 4, 0, 10)
        };
        AddContent(bottleneck, bottleneckValue);
        bottleneckContext = new Label
        {
            Text = "",
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 6)
        };
        AddContent(bottleneck, bottleneckContext);
        gpuNoteLabel = new Label
        {
            Text = S.GpuUnavailable,
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 0, 0, 6),
            Visible = false
        };
        AddContent(bottleneck, gpuNoteLabel);
        body.Controls.Add(bottleneck);

        lastCaptureState = null;
        liveMonitorRefresh = RefreshLiveMonitor;
        RefreshLiveMonitor();
    }

    /// <summary>The big number. It takes the theme's accent, so it follows light and comfort too.</summary>
    private Label MetricValue() => new()
    {
        Text = "—",
        Font = new Font("Segoe UI", 22, FontStyle.Bold),
        ForeColor = accent,
        AutoSize = true
    };

    private void ToggleCapture()
    {
        // A start waits for the previous capture's cleanup, which stops the ETW session and can
        // take several seconds when the button is pressed again straight after Stop. On the UI
        // thread that froze the window on the button he had just pressed, so the work runs on a
        // task and the page refreshes when it settles.
        if (captureToggle is { IsDisposed: false }) captureToggle.Enabled = false;
        _ = Task.Run(() =>
        {
            try
            {
                if (services.Frames.IsCapturing)
                {
                    services.Frames.Stop();
                }
                else
                {
                    // With no session, follow the last app he actually brought to the front: clicking
                    // Start here makes this window the foreground one, so asking Windows now would only
                    // ever answer "GameLagDoctor".
                    var target = services.Performance.IsActive ? services.Performance.TargetProcessId : services.Machine.LastForegroundProcessId;
                    var targetName = services.Performance.IsActive ? services.Performance.TargetName : services.Machine.LastForegroundName;
                    if (!services.Frames.Start(target, targetName, out var errorKey, out var errorArgs))
                        services.Frames.ReportStartFailure(errorKey ?? nameof(S.CaptureFailed), errorArgs);
                }
            }
            catch (Exception error)
            {
                AppLog.Current.Warn("capture toggle failed: " + error.Message);
            }
            finally
            {
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (captureToggle is { IsDisposed: false }) captureToggle.Enabled = true;
                        RefreshLiveMonitor();
                    }));
                }
                catch { }
            }
        });
    }

    /// <summary>
    /// Draws the page from what is already known. Nothing here asks Windows anything: the display
    /// reading and the machine readout arrive on their own tasks, and a value that has not changed
    /// is not written back into its label, because assigning the same text still lays the whole
    /// page out again and this runs several times a second.
    /// </summary>
    private void RefreshLiveMonitor()
    {
        if (captureStateLabel is null || captureToggle is null || frametimeChart is null) return;

        var display = displayReading ?? DisplayRefreshInfo.Unknown;
        RequestDisplayRead();
        SetText(displayLabel, display.CurrentHz is int currentHz
            ? Loc.Format(S.DisplayRefreshLine, currentHz, display.MaxHz ?? currentHz)
            : S.DisplayRefreshUnknown);
        frametimeChart.ReferenceMs = display.FrameBudgetMs;
        frametimeChart.ReferenceLabel = display.CurrentHz is int rate ? Loc.Format(S.MillisecondsValue, 1000.0 / rate) : string.Empty;
        SetText(chartCaption, display.CurrentHz is int captionRate && display.FrameBudgetMs is double budget
            ? Loc.Format(S.FrameTimeChartCaptionWithRefresh, 4.0, captionRate, budget)
            : Loc.Format(S.FrameTimeChartCaptionNoRefresh, 4.0));

        var snapshot = services.Frames.Snapshot();
        var capturing = snapshot.IsCapturing;

        SetText(captureStateLabel, capturing
            ? Loc.Format(S.CaptureStateOn, snapshot.Application ?? S.CaptureWaitingForGame)
            : S.CaptureStateOff);
        if (captureStateLabel is { IsDisposed: false })
        {
            var colour = capturing ? SessionOnColor : SecondaryText;
            if (captureStateLabel.ForeColor != colour) captureStateLabel.ForeColor = colour;
        }
        SetText(captureToggle, capturing ? S.StopCapture : S.StartCapture);
        if (captureToggle is PillButton pill && lastCaptureState != capturing)
        {
            pill.Primary = capturing;
            pill.FillTop = capturing ? ControlPaint.Light(SessionOnColor, 0.16f) : (Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248));
            pill.FillBottom = capturing ? SessionOnColor : (Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248));
            pill.TextColor = capturing ? Color.White : MainText;
            pill.OutlineColor = capturing ? Color.Transparent : (Dark ? Color.FromArgb(46, 62, 86) : Color.FromArgb(214, 224, 238));
            lastCaptureState = capturing;
            captureToggle.Invalidate();
        }

        RefreshMachineNow(snapshot);
        SetText(captureStatusLabel, DescribeStatus(snapshot));
        SetText(framesLabel, snapshot.IsCapturing || snapshot.Frames.HasFrames
            ? snapshot.Targeted
                ? Loc.Format(S.FramesCapturedTarget, snapshot.Frames.FrameCount, snapshot.Application ?? S.CaptureWaitingForGame, snapshot.ApplicationProcessId > 0 ? snapshot.ApplicationProcessId : snapshot.TargetProcessId)
                : Loc.Format(S.FramesCapturedAny, snapshot.Frames.FrameCount, snapshot.Application ?? S.AnyApplication)
            : string.Empty);

        var frames = snapshot.Frames;
        // Nothing is shown as a measurement unless the capture is running and frames are still
        // arriving: a stopped capture or a silent feed must not leave numbers standing.
        var hasData = capturing && frames.HasFrames;
        var waiting = capturing && snapshot.SecondsSinceLastFrame > 1.5;
        // The headline is the short average; the foot line carries the raw last-second figure so
        // the smoothed number is never the only number on screen.
        // A stalled feed dashes the headline rather than leaving a frozen number that still
        // claims to be a measurement.
        SetText(fpsValue, hasData && !waiting ? Loc.Format(S.FpsValue, frames.SmoothedFps) : S.NoReadingYet);
        var raw = Loc.Format(S.FpsValue, frames.Fps);
        var appPrefix = snapshot.Application is string capturedApp ? capturedApp + " · " : string.Empty;
        SetText(fpsFoot, appPrefix + (!hasData
            ? (waiting ? S.WaitingForData : string.Empty)
            : display.CurrentHz is int refreshRate
                ? Loc.Format(S.FpsFootPercentAndRaw, 100.0 * frames.SmoothedFps / refreshRate, refreshRate, raw)
                : Loc.Format(S.FpsFootRawOnly, raw)));
        SetText(onePercentValue, hasData ? Loc.Format(S.FpsValue, frames.OnePercentLowFps) : S.NoReadingYet);
        SetText(pointOnePercentValue, hasData ? Loc.Format(S.FpsValue, frames.PointOnePercentLowFps) : S.NoReadingYet);
        SetText(averageValue, hasData ? Loc.Format(S.MillisecondsValue, frames.AverageFrameTimeMs) : S.NoReadingYet);
        SetText(worstValue, hasData ? Loc.Format(S.MillisecondsValue, frames.WorstFrameTimeMs) : S.NoReadingYet);

        frametimeChart.SetSamples(snapshot.RecentFrames);

        SetText(bottleneckValue, DescribeBottleneck(snapshot.Bottleneck));
        var assessment = snapshot.Bottleneck;
        SetText(bottleneckContext, snapshot.IsCapturing
            ? Loc.Format(S.BottleneckContext, assessment.MachineCpuPercent, CpuText(assessment),
                assessment.BusiestThreadPercent is double thread ? Loc.Format(S.BusiestThreadText, thread) : S.CpuNotMeasured,
                ProcessorTopology.ActiveLogicalProcessors)
            : string.Empty);
        if (gpuNoteLabel is { IsDisposed: false } && gpuNoteLabel.Visible != (snapshot.GpuPercent is null))
            gpuNoteLabel.Visible = snapshot.GpuPercent is null;
    }

    /// <summary>
    /// Asks for the display reading on a task. Reading it enumerates every mode Windows lists for
    /// the monitor - up to 512 of them - which is not work for the thread that draws the window,
    /// and it is only re-read when the cached answer is older than the service's own window.
    /// </summary>
    private void RequestDisplayRead()
    {
        if (readingDisplay || IsDisposed || !IsHandleCreated) return;
        if (displayReading is not null && DateTime.UtcNow - displayReadAt < TimeSpan.FromSeconds(5)) return;
        readingDisplay = true;
        var handle = Handle;
        _ = Task.Run(() =>
        {
            DisplayRefreshInfo info;
            try { info = services.Display.Read(handle); }
            catch { info = DisplayRefreshInfo.Unknown; }
            try
            {
                BeginInvoke((Action)(() =>
                {
                    displayReading = info;
                    displayReadAt = DateTime.UtcNow;
                    readingDisplay = false;
                    RefreshLiveMonitor();
                }));
            }
            catch { readingDisplay = false; }
        });
    }

    /// <summary>Assigns text only when it differs: the same string still costs a full page layout.</summary>
    private static void SetText(Label? label, string value)
    {
        if (label is null || label.IsDisposed) return;
        if (string.Equals(label.Text, value, StringComparison.Ordinal)) return;
        label.Text = value;
    }

    /// <summary>Assigns a button caption only when it differs.</summary>
    private static void SetText(Button? button, string value)
    {
        if (button is null || button.IsDisposed) return;
        if (string.Equals(button.Text, value, StringComparison.Ordinal)) return;
        button.Text = value;
    }

    /// <summary>
    /// The "what is running right now" block: the process the frames come from, and the busiest
    /// processes by CPU and memory as the machine reports them. Nothing is filled in when a
    /// reading is missing; the line says it is still reading instead.
    /// </summary>
    private void RefreshMachineNow(LiveMonitorSnapshot snapshot)
    {
        if (machineCaptureLabel is not null)
        {
            if (!snapshot.IsCapturing)
            {
                SetText(machineCaptureLabel, S.MachineWaiting);
            }
            else if (snapshot.Application is string app)
            {
                var name = snapshot.ApplicationProcessId > 0
                    ? Loc.Format(S.ProcessWithPid, app, snapshot.ApplicationProcessId)
                    : app;
                SetText(machineCaptureLabel, snapshot.SecondsSinceLastFrame > 1.5
                    ? Loc.Format(S.MachineCapturingWaiting, name)
                    : Loc.Format(S.MachineCapturing, name, Loc.Format(S.FpsValue, snapshot.Frames.Fps)));
            }
            else
            {
                SetText(machineCaptureLabel, S.CaptureWaiting);
            }
        }

        var activity = services.Machine.Current;
        SetText(machineCpuLabel, activity.HasCpu
            ? Loc.Format(S.MachineTopCpu, JoinProcesses(activity.TopCpu, entry => Loc.Format(S.ProcessCpuEntry, entry.Name, entry.CpuPercent)))
            : S.MachineReading);
        SetText(machineMemoryLabel, activity.TopMemory.Count > 0
            ? Loc.Format(S.MachineTopMemory, JoinProcesses(activity.TopMemory, entry => Loc.Format(S.ProcessMemoryEntry, entry.Name, DescribeMemory(entry.MemoryMb))))
            : S.MachineReading);
    }

    private static string JoinProcesses(IReadOnlyList<LiveProcessSample> entries, Func<LiveProcessSample, string> render)
        => string.Join(" · ", entries.Select(render));

    private static string DescribeMemory(double megabytes) => megabytes >= 1024
        ? (megabytes / 1024.0).ToString("0.0") + " GB"
        : megabytes.ToString("0") + " MB";

    private static string DescribeStatus(LiveMonitorSnapshot snapshot)
    {
        if (snapshot.StatusKey is not null) return Loc.Format(snapshot.StatusKey, snapshot.StatusArgs);
        return snapshot.State switch
        {
            CaptureState.Starting or CaptureState.WaitingForFrames => S.CaptureWaiting,
            _ => string.Empty
        };
    }

    /// <summary>The process's CPU as text, or "not measured" - never a zero standing in for unknown.</summary>
    private static string CpuText(BottleneckAssessment assessment) => assessment.GameCpuPercent is double game
        ? Loc.Format(S.CpuShareText, game, assessment.CoresUsed)
        : S.CpuNotMeasured;

    private static string DescribeBottleneck(BottleneckAssessment assessment) => assessment.Kind switch
    {
        BottleneckKind.GpuLimited => Loc.Format(S.BottleneckGpu, assessment.GpuPercent ?? 0, CpuText(assessment), assessment.Fps, assessment.CoresUsed),
        BottleneckKind.CpuLimited => Loc.Format(S.BottleneckCpu, CpuText(assessment), assessment.GpuPercent ?? 0, assessment.Fps, assessment.CoresUsed),
        BottleneckKind.NearGpuLimit => Loc.Format(S.BottleneckNearGpu, assessment.GpuPercent ?? 0, CpuText(assessment), assessment.Fps, assessment.CoresUsed),
        BottleneckKind.Balanced => Loc.Format(S.BottleneckBalanced, assessment.GpuPercent ?? 0, CpuText(assessment), assessment.Fps, assessment.CoresUsed),
        _ => S.BottleneckUnknown
    };
}
