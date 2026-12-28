using System.Diagnostics;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Formatting;
using GameLagDoctor.Models;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
    /// <summary>The last rendered scan, so switching the language or the theme does not throw it away.</summary>
    private string lastScanText = string.Empty;

    private readonly System.Windows.Forms.Timer scanClock = new() { Interval = 1000 };
    private Stopwatch? activeScanWatch;
    private Label? scanTimerLabel, scanStageLabel;
    private readonly System.Windows.Forms.Timer latencyTimer = new() { Interval = 1000 };
    private Button? latencyToggle;
    private Label? latencyVerdictLabel, latencyDpcLabel, latencyDelayLabel, latencyNoteLabel, latencyAliveLabel;
    private bool? lastLatencyMeasuring;
    private bool latencyTimerHooked;
    private bool scanClockHooked;
    private ProgressBar? scanProgressBar;
    private TimeSpan expectedScanDuration = TimeSpan.FromMinutes(20);

    private void BuildDiagnostics(FlowLayoutPanel body)
    {
        // The scan clock was never ticked, so the timer sat at 00:00 for the whole scan.
        if (!scanClockHooked)
        {
            scanClock.Tick += (_, _) => { try { UpdateScanClock(); } catch { } };
            scanClockHooked = true;
        }
        lastLatencyMeasuring = null;
        var card = Card(S.WindowsHealthChecks);
        AddParagraph(card, S.TheQuickScanChecksDriveSpace);
        var report = Report(lastScanText.Length > 0 ? lastScanText : S.SelectStartScanToGenerateA);

        var scanInfo = new Panel
        {
            Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 900) - 90),
            Height = 96,
            BackColor = Dark ? Color.FromArgb(17, 27, 43) : Color.FromArgb(244, 248, 253),
            Margin = new Padding(0, 8, 0, 8),
            Padding = new Padding(15),
            Visible = false
        };
        scanTimerLabel = new Label { Dock = DockStyle.Top, Height = 26, ForeColor = MainText, Font = new Font("Segoe UI", 11, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        scanStageLabel = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = SecondaryText, Font = new Font("Segoe UI", 9.5f), TextAlign = ContentAlignment.MiddleLeft };
        scanProgressBar = new ProgressBar { Dock = DockStyle.Bottom, Height = 7, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 24, Visible = false };
        scanInfo.Controls.Add(scanTimerLabel);
        scanInfo.Controls.Add(scanProgressBar);
        scanInfo.Controls.Add(scanStageLabel);

        Button quick = null!;
        Button deep = null!;
        Button stopCheck = null!;
        CancellationTokenSource? scanCancel = null;
        var quickDone = false;
        var progress = new Progress<string>(stage =>
        {
            if (!IsDisposed && scanStageLabel is { IsDisposed: false }) scanStageLabel.Text = stage;
        });

        async Task RunAsync(Button button, Func<CancellationToken, ScanReport> work, string runningLabel, bool isDeep)
        {
            quick.Enabled = false;
            deep.Enabled = false;
            button.Text = runningLabel;
            UseWaitCursor = true;
            expectedScanDuration = isDeep ? TimeSpan.FromMinutes(15) : TimeSpan.FromSeconds(8);
            activeScanWatch = Stopwatch.StartNew();
            scanInfo.Visible = true;
            scanProgressBar.Visible = true;
            scanStageLabel.Text = S.PreparingWindowsChecks;
            UpdateScanClock();
            scanClock.Start();
            SetStatus(S.ScanningWindows);
            scanCancel?.Dispose();
            scanCancel = new CancellationTokenSource();
            var token = scanCancel.Token;
            // The slow check can run for fifteen minutes, so it gets a way out.
            if (stopCheck is { IsDisposed: false }) stopCheck.Visible = isDeep;
            try
            {
                var result = ScanReportFormatter.Render(await Task.Run(() => work(token), token));
                activeScanWatch.Stop();
                if (isDeep) report.Text = quickDone && report.Text.Trim().Length > 0 ? report.Text.TrimEnd() + Environment.NewLine + Environment.NewLine + result : result;
                else { report.Text = result; quickDone = true; }
                lastScanText = report.Text;
                scanStageLabel.Text = S.ScanCompleted;
                SetStatus(S.ScanFinished);
            }
            catch (OperationCanceledException)
            {
                scanStageLabel.Text = S.DeepCheckCancelled;
                SetStatus(S.DeepCheckCancelled);
                report.Text = (report.Text.TrimEnd().Length > 0 ? report.Text.TrimEnd() + Environment.NewLine + Environment.NewLine : string.Empty) + S.DeepCheckCancelled;
            }
            catch (Exception ex)
            {
                report.Text = S.UnableToCompleteTheScan + ex.Message;
                lastScanText = report.Text;
                scanStageLabel.Text = S.ScanEndedWithAnError;
                SetStatus(S.ScanFailed);
            }
            finally
            {
                if (stopCheck is { IsDisposed: false }) stopCheck.Visible = false;
                scanClock.Stop();
                scanProgressBar.Visible = false;
                UseWaitCursor = false;
                if (!quick.IsDisposed) { quick.Enabled = true; quick.Text = S.QuickScan; }
                if (!deep.IsDisposed) { deep.Enabled = true; deep.Text = S.WindowsFileCheckSlow; }
            }
        }

        var dismBox = new CheckBox
        {
            Text = S.DeepCheckDism,
            AutoSize = true,
            Checked = false,
            ForeColor = MainText,
            Font = new Font("Segoe UI", 10),
            Margin = new Padding(0, 4, 0, 2)
        };
        quick = Action(S.QuickScan, async () => await RunAsync(quick, _ => services.Diagnostics.ScanQuick(progress), S.Scanning, false));
        deep = SecondaryAction(S.WindowsFileCheckSlow, async () => await RunAsync(deep, token => services.Diagnostics.ScanWindowsFileCheck(progress, dismBox.Checked, token), S.CheckingFiles, true));
        stopCheck = SecondaryAction(S.DeepCheckCancel, () => scanCancel?.Cancel());
        stopCheck.Visible = false;
        AddContent(card, quick);
        AddContent(card, deep);
        AddContent(card, stopCheck);
        AddContent(card, dismBox);
        AddContent(card, scanInfo);
        body.Controls.Add(card);

        var latency = Card(S.LatencyCardTitle);
        AddParagraph(latency, S.LatencyIntro);

        var latencyRow = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 0, 0, 10) };
        latencyToggle = MakeButton(string.Empty, () => { }, SessionOnColor, Color.White);
        latencyToggle.AutoSize = true;
        latencyToggle.MinimumSize = new Size(190, 42);
        latencyToggle.Margin = new Padding(0);
        latencyToggle.Click += (_, _) => ToggleLatency();
        latencyRow.Controls.Add(latencyToggle);
        AddContent(latency, latencyRow);

        latencyVerdictLabel = new Label
        {
            Text = "",
            AutoSize = true,
            Font = new Font("Segoe UI", 12, FontStyle.Bold),
            ForeColor = MainText,
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 2, 0, 8)
        };
        AddContent(latency, latencyVerdictLabel);
        latencyAliveLabel = LatencyLine();
        AddContent(latency, latencyAliveLabel);
        latencyDpcLabel = LatencyLine();
        AddContent(latency, latencyDpcLabel);
        latencyDelayLabel = LatencyLine();
        AddContent(latency, latencyDelayLabel);
        latencyNoteLabel = LatencyLine();
        latencyNoteLabel.Text = S.LatencyLimit;
        AddContent(latency, latencyNoteLabel);
        body.Controls.Add(latency);

        if (!latencyTimerHooked)
        {
            latencyTimer.Tick += (_, _) => { try { RefreshLatency(); } catch { } };
            latencyTimerHooked = true;
        }
        RefreshLatency();

        body.Controls.Add(report);
    }

    private Label LatencyLine() => new()
    {
        Text = "",
        AutoSize = true,
        ForeColor = SecondaryText,
        Font = new Font("Segoe UI", 10.5f),
        MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
        Margin = new Padding(0, 0, 0, 6)
    };

    private void ToggleLatency()
    {
        if (services.Latency.IsMeasuring)
        {
            services.Latency.Stop();
            latencyTimer.Stop();
        }
        else
        {
            services.Latency.Start();
            latencyTimer.Start();
        }
        RefreshLatency();
    }

    private void RefreshLatency()
    {
        var snapshot = services.Latency.Snapshot();
        var measuring = snapshot.Measuring;

        if (latencyToggle is not null)
        {
            latencyToggle.Text = measuring ? S.LatencyStop : S.LatencyStart;
            if (latencyToggle is PillButton pill && lastLatencyMeasuring != measuring)
            {
                pill.Primary = measuring;
                pill.FillTop = measuring ? ControlPaint.Light(SessionOnColor, 0.16f) : (Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248));
                pill.FillBottom = measuring ? SessionOnColor : (Dark ? Color.FromArgb(38, 52, 73) : Color.FromArgb(234, 240, 248));
                pill.TextColor = measuring ? Color.White : MainText;
                pill.OutlineColor = measuring ? Color.Transparent : (Dark ? Color.FromArgb(46, 62, 86) : Color.FromArgb(214, 224, 238));
                lastLatencyMeasuring = measuring;
                latencyToggle.Invalidate();
            }
        }

        if (latencyVerdictLabel is not null)
        {
            latencyVerdictLabel.Text = DescribeLatency(snapshot);
            latencyVerdictLabel.ForeColor = snapshot.Verdict switch
            {
                LatencyVerdictKind.HeavyInterference => Color.FromArgb(226, 96, 92),
                LatencyVerdictKind.SomeInterference => Color.FromArgb(226, 168, 78),
                _ => MainText
            };
        }

        // The liveness line: proof that something is actually running, and which part of it is
        // not. It is shown whenever measuring, and also after a failure so the reason stays.
        if (latencyAliveLabel is not null)
        {
            latencyAliveLabel.Text = measuring || snapshot.Probe.Error is not null
                ? DescribeProbeLine(snapshot)
                : snapshot.Delay.HasSamples ? DescribeStoppedLine(snapshot) : string.Empty;
        }

        if (latencyDpcLabel is not null)
        {
            latencyDpcLabel.Text = measuring ? DescribeDpcLine(snapshot.Dpc) : string.Empty;
        }
        if (latencyDelayLabel is not null)
        {
            var delay = snapshot.Delay;
            latencyDelayLabel.Text = delay.HasSamples
                ? Loc.Format(S.LatencyDelayLine, delay.MedianMs, delay.P95Ms, delay.P99Ms, delay.MaxMs, delay.Over5Ms, delay.Over10Ms, delay.Samples, delay.WindowSeconds)
                : measuring ? S.LatencyNoSamplesYet : string.Empty;
        }
    }

    /// <summary>The plain-language line, with the numbers it was read from still attached to it.</summary>
    private static string DescribeLatency(LatencySnapshot snapshot)
    {
        if (!snapshot.Measuring) return S.LatencyIdle;
        var delay = snapshot.Delay;
        if (!delay.HasSamples) return S.LatencyNoSamplesYet;
        if (!snapshot.Probe.TimerResolutionRaised) return S.LatencyTimerFailed;

        var share = snapshot.Dpc.HasShare ? Loc.Format(S.LatencyShareValue, snapshot.Dpc.Share) : S.LatencyShareUnknown;
        return snapshot.Verdict switch
        {
            LatencyVerdictKind.HeavyInterference => Loc.Format(S.LatencyVerdictHeavy, delay.MaxMs, delay.Over10Ms, delay.WindowSeconds, share),
            LatencyVerdictKind.SomeInterference => Loc.Format(S.LatencyVerdictSome, delay.MaxMs, delay.Over5Ms, delay.WindowSeconds, share),
            LatencyVerdictKind.Quiet => Loc.Format(S.LatencyVerdictQuiet, delay.MaxMs, delay.WindowSeconds, share),
            _ => S.LatencyNotEnoughYet
        };
    }

    /// <summary>After Stop the numbers stay on screen, so they say how old they are.</summary>
    private static string DescribeStoppedLine(LatencySnapshot snapshot)
    {
        var age = snapshot.StoppedAt == DateTime.MinValue ? 0 : (DateTime.UtcNow - snapshot.StoppedAt).TotalSeconds;
        return Loc.Format(S.LatencyStoppedAge, snapshot.Delay.Samples, age);
    }

    /// <summary>Probe thread state, samples collected and whether the counters were read - the "is it alive" line.</summary>
    private static string DescribeProbeLine(LatencySnapshot snapshot)
    {
        var probe = snapshot.Probe;
        var parts = new List<string>
        {
            probe.Running
                ? S.LatencyProbeRunning
                : probe.Error is not null ? Loc.Format(S.LatencyProbeFailed, probe.Error) : S.LatencyProbeStopped,
            Loc.Format(S.LatencyAliveSamples, snapshot.Delay.Samples),
            probe.HasSample ? Loc.Format(S.LatencyAliveLastSample, probe.SecondsSinceLastSample) : S.LatencyAliveNoSampleYet,
            probe.TimerResolutionRaised ? S.LatencyTimerRaised : S.LatencyTimerNotRaised,
            snapshot.Dpc.AnyAvailable ? S.LatencyCountersReading : S.LatencyCountersMissing
        };
        return string.Join(" · ", parts);
    }

    /// <summary>Only the parts of the DPC reading that Windows actually published.</summary>
    private static string DescribeDpcLine(DpcReading dpc)
    {
        var parts = new List<string>();
        if (dpc.DpcPercent is double dpcPercent) parts.Add(Loc.Format(S.LatencyDpcTimePart, dpcPercent));
        if (dpc.InterruptPercent is double interruptPercent) parts.Add(Loc.Format(S.LatencyInterruptTimePart, interruptPercent));
        if (dpc.DpcRate is double dpcRate) parts.Add(Loc.Format(S.LatencyDpcRatePart, dpcRate));
        if (dpc.InterruptsPerSecond is double interrupts) parts.Add(Loc.Format(S.LatencyInterruptRatePart, interrupts));
        if (dpc.WorstCoreDpc is double worst) parts.Add(Loc.Format(S.LatencyWorstCorePart, dpc.WorstCore, worst));
        return parts.Count > 0 ? string.Join(" · ", parts) : S.LatencyCountersUnavailable;
    }

    private void UpdateScanClock()
    {
        if (activeScanWatch is null || scanTimerLabel is null || scanTimerLabel.IsDisposed) return;
        var elapsed = activeScanWatch.Elapsed;
        var remaining = expectedScanDuration - elapsed;
        scanTimerLabel.Text = remaining > TimeSpan.Zero
            ? Loc.Format(S.EstimatedTimeRemainingElapsed, FormatClock(remaining), FormatClock(elapsed))
            : Loc.Format(S.EstimatePassedStillScanningElapsed, FormatClock(elapsed));
    }

    private static string FormatClock(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes:00}:{time.Seconds:00}";
}
