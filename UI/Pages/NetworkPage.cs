using GameLagDoctor.Core;
using GameLagDoctor.Services;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
    private Label? networkStateLabel;
    private Button? networkToggle;
    private Action? networkStateRefresh;

    private void BuildNetwork(FlowLayoutPanel body)
    {
        var live = Card(S.ConnectionQuality);
        AddParagraph(live, S.PingIsHowLongAPacket);
        var targetLabel = new Label { AutoSize = true, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 0, 0, 6), Text = S.NotMeasuredYet };
        var big = new Label { Text = "—", Font = new Font("Segoe UI", 26, FontStyle.Bold), ForeColor = MainText, AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
        var verdict = new Label { Text = "", Font = new Font("Segoe UI", 13, FontStyle.Bold), ForeColor = SecondaryText, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
        var detail = new Label { Text = "", Font = new Font("Segoe UI", 11.5f), ForeColor = SecondaryText, AutoSize = true, Margin = new Padding(0, 0, 0, 12) };
        var chart = new LatencyChart
        {
            Width = Math.Max(480, (pageHost?.ClientSize.Width ?? 920) - 96),
            Height = 100,
            Margin = new Padding(0, 0, 0, 14),
            Accent = accent,
            GridColor = Dark ? Color.FromArgb(32, 46, 66) : Color.FromArgb(224, 232, 243)
        };
        AddContent(live, targetLabel);
        AddContent(live, big);
        AddContent(live, verdict);
        AddContent(live, detail);
        AddContent(live, chart);

        CancellationTokenSource? measuring = null;
        void Show(NetworkTuningService.Stats stats)
        {
            if (stats is null) return;
            big.Text = stats.HasData ? string.Format("{0:0} ms", stats.Avg) : "—";
            detail.Text = Loc.Format(S.Min00MsMax1, stats.Min, stats.Max, stats.Jitter, stats.LossPct, stats.Received, stats.Sent);
            var quality = services.Network.Verdict(stats);
            verdict.Text = quality switch
            {
                "good" => S.StableConnection,
                "ok" => S.UsableWithSomeSpikes,
                "bad" => S.UnstableConnection,
                _ => S.NoReplies
            };
            verdict.ForeColor = quality switch
            {
                "good" => Color.FromArgb(46, 196, 138),
                "ok" => Color.FromArgb(232, 170, 98),
                "bad" => Color.FromArgb(240, 96, 96),
                _ => SecondaryText
            };
            chart.Add(stats.Last);
        }

        var row = ButtonRow();
        row.Controls.Add(Action(S.Measure30Seconds, async () =>
        {
            measuring?.Cancel();
            var source = new CancellationTokenSource();
            measuring = source;
            chart.Clear();
            big.Text = "…";
            verdict.Text = S.Measuring;
            verdict.ForeColor = SecondaryText;
            targetLabel.Text = S.MeasuringAgainst;
            try
            {
                // Picking the target spawns PowerShell; doing it here would freeze the window before
                // the measurement even started.
                var stats = await Task.Run(() =>
                {
                    var target = services.Network.PickTarget();
                    return services.Network.Measure(30, target, snapshot => BeginInvoke(new System.Action(() => Show(snapshot))), source.Token);
                });
                Show(stats);
                targetLabel.Text = Loc.Format(S.MeasuredAgainstTarget, stats.Target);
            }
            catch (Exception ex) { targetLabel.Text = ex.Message; }
        }));
        row.Controls.Add(SecondaryAction(S.Stop, () => measuring?.Cancel()));
        AddContent(live, row);
        body.Controls.Add(live);

        var tweaks = Card(S.NetworkTuningForTheGamingSession);
        AddParagraph(tweaks, S.TheseAreAppliedWhenAPerformance);

        CheckBox Option(string text, bool on) => new() { Text = text, Checked = on, AutoSize = true, ForeColor = MainText, Font = new Font("Segoe UI", 11), Margin = new Padding(0, 3, 0, 3) };
        var nagle = Option(S.TurnOffNagleSoSmallGame, true);
        var throttle = Option(S.TurnOffWindowsNetworkThrottlingAnd, true);
        var nic = Option(S.StopWindowsFromPoweringDownThe, true);
        var background = Option(S.PauseWindowsBackgroundDownloadsDuringThe, true);
        AddContent(tweaks, background);
        var qosNote = new Label
        {
            Text = S.TrafficPriorityQoSForTheGame,
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 8, 0, 10)
        };
        AddContent(tweaks, nagle);
        AddContent(tweaks, throttle);
        AddContent(tweaks, nic);
        AddContent(tweaks, qosNote);

        var stateRow = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 12) };
        networkStateLabel = new Label { AutoSize = true, Font = new Font("Segoe UI", 12.5f, FontStyle.Bold), Margin = new Padding(0, 9, 16, 0) };
        networkToggle = MakeButton("", () => { }, accent, Color.White);
        networkToggle.AutoSize = true;
        networkToggle.MinimumSize = new Size(190, 44);
        networkToggle.Margin = new Padding(0);
        stateRow.Controls.Add(networkStateLabel);
        stateRow.Controls.Add(networkToggle);
        AddContent(tweaks, stateRow);

        void RefreshNetworkState()
        {
            if (networkStateLabel is null || networkToggle is null) return;
            var on = services.Network.IsApplied;
            networkStateLabel.Text = on ? S.NetworkTuningIsON : S.NetworkTuningIsOFF;
            networkStateLabel.ForeColor = on ? Color.FromArgb(46, 196, 138) : SecondaryText;
            networkToggle.Text = on ? S.TurnOffAndRestore : S.TurnOnNow;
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

        var report = Report(S.NothingAppliedYet, 170);
        AddContent(tweaks, report);
        networkToggle.Click += async (_, _) =>
        {
            // Applying writes registry values for every adapter and asks sc.exe about three
            // services; on the UI thread that froze the window for seconds.
            var toggle = networkToggle!;
            toggle.Enabled = false;
            SetStatus(S.ApplyingChanges);
            try
            {
                var messages = await Task.Run(() => services.Network.IsApplied
                    ? services.Network.Restore()
                    : services.Network.Apply(null, nagle.Checked, throttle.Checked, nic.Checked, false, background.Checked));
                report.Text = messages.Count == 0
                    ? S.NothingToChange
                    : string.Join(Environment.NewLine, messages.Select(message => message.Render()));
                SetStatus(services.Network.IsApplied ? S.NetworkTuningIsOn : S.NetworkSettingsRestored);
            }
            catch (Exception ex)
            {
                report.Text = ex.Message;
                SetStatus(ex.Message);
            }
            finally
            {
                if (!toggle.IsDisposed) toggle.Enabled = true;
                RefreshNetworkState();
            }
        };
        RefreshNetworkState();
        body.Controls.Add(tweaks);
    }
}
