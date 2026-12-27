using System.Diagnostics;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Formatting;
using GameLagDoctor.Models;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
    private readonly System.Windows.Forms.Timer scanClock = new() { Interval = 1000 };
    private Stopwatch? activeScanWatch;
    private Label? scanTimerLabel, scanStageLabel;
    private ProgressBar? scanProgressBar;
    private TimeSpan expectedScanDuration = TimeSpan.FromMinutes(20);

    private void BuildDiagnostics(FlowLayoutPanel body)
    {
        var card = Card(S.WindowsHealthChecks);
        AddParagraph(card, S.TheQuickScanChecksDriveSpace);
        var report = Report(S.SelectStartScanToGenerateA);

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
        var quickDone = false;
        var progress = new Progress<string>(stage =>
        {
            if (!IsDisposed && scanStageLabel is { IsDisposed: false }) scanStageLabel.Text = stage;
        });

        async Task RunAsync(Button button, Func<ScanReport> work, string runningLabel, bool isDeep)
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
            try
            {
                var result = ScanReportFormatter.Render(await Task.Run(work));
                activeScanWatch.Stop();
                if (isDeep) report.Text = quickDone && report.Text.Trim().Length > 0 ? report.Text.TrimEnd() + Environment.NewLine + Environment.NewLine + result : result;
                else { report.Text = result; quickDone = true; }
                scanStageLabel.Text = S.ScanCompleted;
                SetStatus(S.ScanFinished);
            }
            catch (Exception ex)
            {
                report.Text = S.UnableToCompleteTheScan + ex.Message;
                scanStageLabel.Text = S.ScanEndedWithAnError;
                SetStatus(S.ScanFailed);
            }
            finally
            {
                scanClock.Stop();
                scanProgressBar.Visible = false;
                UseWaitCursor = false;
                if (!quick.IsDisposed) { quick.Enabled = true; quick.Text = S.QuickScan; }
                if (!deep.IsDisposed) { deep.Enabled = true; deep.Text = S.WindowsFileCheckSlow; }
            }
        }

        quick = Action(S.QuickScan, async () => await RunAsync(quick, () => services.Diagnostics.ScanQuick(progress), S.Scanning, false));
        deep = SecondaryAction(S.WindowsFileCheckSlow, async () => await RunAsync(deep, () => services.Diagnostics.ScanWindowsFileCheck(progress), S.CheckingFiles, true));
        AddContent(card, quick);
        AddContent(card, deep);
        AddContent(card, scanInfo);
        body.Controls.Add(card);
        body.Controls.Add(report);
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
