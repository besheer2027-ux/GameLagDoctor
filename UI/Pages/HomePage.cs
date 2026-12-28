using System.Diagnostics;
using GameLagDoctor.Core;
using GameLagDoctor.Services;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
    private void BuildHome(FlowLayoutPanel body)
    {
        var cards = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowOnly,
            Width = Math.Max(690, (pageHost?.ClientSize.Width ?? 920) - 38),
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Background,
            Margin = new Padding(0, 0, 0, 18),
            Padding = new Padding(0)
        };
        for (var i = 0; i < 3; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));

        cpuNumber = new Label { Text = "—", Font = new Font("Segoe UI", 32, FontStyle.Bold), ForeColor = accent, AutoSize = true };
        ramNumber = new Label { Text = "—", Font = new Font("Segoe UI", 32, FontStyle.Bold), ForeColor = accent, AutoSize = true };
        cards.Controls.Add(Metric(S.CPULoad, cpuNumber, S.LiveProcessorUsage, NavGlyph.Processor), 0, 0);
        cards.Controls.Add(Metric(S.Memory, ramNumber, S.RAMCurrentlyInUse, NavGlyph.Memory), 1, 0);
        cards.Controls.Add(Metric(S.System,
            new Label { Text = Environment.Is64BitOperatingSystem ? S.Architecture64 : S.Architecture32, Font = new Font("Segoe UI", 32, FontStyle.Bold), ForeColor = accent, AutoSize = true },
            $"{Environment.ProcessorCount} {S.LogicalProcessors}", NavGlyph.System), 2, 0);
        body.Controls.Add(cards);

        var overview = Card(S.YourDeviceAtAGlance);
        AddParagraph(overview, S.GameLagDoctorBringsSystemInformationHealthChecks);
        var actions = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 8, 0, 0) };
        // One primary action per page, and it is the only one that changes anything: the gaming
        // session is what the app is for, and the other two only read and report. Three equally
        // filled buttons gave the eye nowhere to land.
        actions.Controls.Add(SecondaryAction(S.ViewDeviceDetails, () => ShowPage("device")));
        actions.Controls.Add(SecondaryAction(S.RunDiagnostics, () => ShowPage("diagnostics")));
        actions.Controls.Add(Action(S.GamingSettings, () => ShowPage("boost")));
        AddContent(overview, actions);
        body.Controls.Add(overview);

        var info = Card(S.AboutPerformanceLimits);
        AddParagraph(info, S.WindowsPowerAndGPUPreferencesCan);
        body.Controls.Add(info);

        body.Controls.Add(BuildUpdatesCard());
    }

    /// <summary>
    /// The update check. It reads the project's GitHub releases, says plainly that nothing is
    /// downloaded or installed by itself, and gives the release page instead of taking over.
    /// </summary>
    private TableLayoutPanel BuildUpdatesCard()
    {
        var updates = Card(S.UpdatesTitle);
        AddParagraph(updates, S.UpdatesIntro);
        AddParagraph(updates, S.UpdatesNoSignature);

        updateStateLabel = new Label
        {
            Text = Loc.Format(S.UpdateCurrent, UpdateService.CurrentVersion.ToString(3)),
            AutoSize = true,
            ForeColor = MainText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 2, 0, 8)
        };
        AddContent(updates, updateStateLabel);

        var row = ButtonRow();
        row.Controls.Add(Action(S.UpdateCheckButton, () => _ = CheckForUpdates()));
        row.Controls.Add(SecondaryAction(S.UpdateOpenRelease, OpenReleasePage));
        AddContent(updates, row);
        return updates;
    }

    private Label? updateStateLabel;

    private async Task CheckForUpdates()
    {
        if (updateStateLabel is null || updateStateLabel.IsDisposed) return;
        updateStateLabel.Text = S.UpdateChecking;
        UpdateCheckResult result;
        try { result = await services.Updates.CheckAsync(); }
        catch (Exception error) { result = new UpdateCheckResult(UpdateState.Failed, Detail: error.Message); }
        if (updateStateLabel.IsDisposed) return;
        updateStateLabel.Text = result.State switch
        {
            UpdateState.UpToDate => Loc.Format(S.UpdateUpToDate, result.Tag ?? UpdateService.CurrentVersion.ToString(3)),
            UpdateState.Available => Loc.Format(S.UpdateAvailable, result.Tag ?? "?", result.PublishedAt?.ToLocalTime().ToString("yyyy-MM-dd") ?? "?"),
            UpdateState.NoReleases => S.UpdateNoReleases,
            _ => Loc.Format(S.UpdateFailed, result.Detail ?? string.Empty)
        };
        AppLog.Current.Info($"update check: {result.State} {result.Tag} {result.Detail}".TrimEnd());
    }

    private void OpenReleasePage()
    {
        try { Process.Start(new ProcessStartInfo(UpdateService.ReleasesPage) { UseShellExecute = true }); }
        catch (Exception error) { Error(error.Message); }
    }
}
