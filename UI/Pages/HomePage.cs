using System.Diagnostics;
using GameLagDoctor.Infrastructure;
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
            $"{ProcessorTopology.ActiveLogicalProcessors} {S.LogicalProcessors}", NavGlyph.System), 2, 0);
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
    /// The update check. It compares the newest file uploaded to the release page with the moment
    /// this build was compiled, says plainly that nothing is downloaded or installed by itself, and
    /// gives the release page instead of taking over.
    /// </summary>
    private TableLayoutPanel BuildUpdatesCard()
    {
        var updates = Card(S.UpdatesTitle);
        AddParagraph(updates, S.UpdatesIntro);
        AddParagraph(updates, S.UpdatesNoSignature);

        var buildLabel = new Label
        {
            Text = Loc.Format(S.UpdateCurrent, BuildStampText()),
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 9.5f),
            // The stamp is Latin text and digits. Handed to the Arabic page's right-to-left layout
            // it is reordered around the separators, so it is drawn as its own left-to-right run.
            RightToLeft = RightToLeft.No,
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 2, 0, 4)
        };
        AddContent(updates, buildLabel);

        // Nothing is claimed before the first check answers: an empty line is honest, a line that
        // says "you are current" before anything was read is not. A page rebuilt by a language or
        // theme switch keeps the answer the last check gave, in the new language.
        updateStateLabel = new Label
        {
            Text = UpdateStateText(lastUpdateResult) ?? string.Empty,
            AutoSize = true,
            ForeColor = lastUpdateResult?.State == UpdateState.Available ? accent : MainText,
            Font = new Font("Segoe UI", 10.5f),
            MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0),
            Margin = new Padding(0, 2, 0, 8)
        };
        AddContent(updates, updateStateLabel);

        var row = ButtonRow();
        row.Controls.Add(Action(S.UpdateCheckButton, () => _ = CheckForUpdates(manual: true)));
        row.Controls.Add(SecondaryAction(S.UpdateOpenRelease, OpenReleasePage));
        AddContent(updates, row);

        // The check runs once, by itself, a couple of seconds after the page is up: he asked the
        // app to tell him, not to wait until he remembers to press something. It is one background
        // read on a timer; nothing on screen waits for it.
        if (!updateAutoCheckStarted)
        {
            updateAutoCheckStarted = true;
            var automatic = new System.Windows.Forms.Timer { Interval = 2500 };
            automatic.Tick += (_, _) =>
            {
                automatic.Stop();
                automatic.Dispose();
                _ = CheckForUpdates(manual: false);
            };
            automatic.Start();
        }
        return updates;
    }

    private Label? updateStateLabel;
    private UpdateCheckResult? lastUpdateResult;
    private bool checkingUpdates;
    private bool updateAutoCheckStarted;
    private bool updateNoticeShown;

    private async Task CheckForUpdates(bool manual)
    {
        if (checkingUpdates) return;
        var label = updateStateLabel;
        if (label is null || label.IsDisposed) return;
        checkingUpdates = true;
        var previous = label.Text;
        try
        {
            if (manual) label.Text = S.UpdateChecking;
            UpdateCheckResult result;
            try { result = await services.Updates.CheckAsync(); }
            catch (Exception error) { result = new UpdateCheckResult(UpdateState.Failed, Detail: error.Message); }
            if (label.IsDisposed) return;
            lastUpdateResult = result;
            // A check that did not finish says nothing at all: an unreachable GitHub is not
            // evidence of a newer build, so the line keeps whatever it said before.
            label.Text = UpdateStateText(result) ?? previous;
            label.ForeColor = result.State == UpdateState.Available ? accent : MainText;
            AppLog.Current.Info($"update check: {result.State} {result.Tag} {result.Detail}".TrimEnd());
            if (result.State == UpdateState.Available && !updateNoticeShown)
            {
                updateNoticeShown = true;
                TrayHost.Show(S.UpdatesTitle, S.UpdateNoticeBody);
            }
        }
        finally { checkingUpdates = false; }
    }

    /// <summary>
    /// What the card says about one check, or null when the check could not tell - which is what
    /// keeps a failure from being turned into a claim.
    /// </summary>
    private static string? UpdateStateText(UpdateCheckResult? result) => result?.State switch
    {
        UpdateState.Available => Loc.Format(S.UpdateAvailable, UploadedAt(result!.NewestUpload)),
        UpdateState.UpToDate => Loc.Format(S.UpdateUpToDate, UploadedAt(result!.NewestUpload)),
        UpdateState.NoReleases => S.UpdateNoReleases,
        UpdateState.Unstamped => S.UpdateUnstamped,
        _ => null
    };

    /// <summary>
    /// The upload time as a short local date and time, or a dash when GitHub gave none. It is
    /// wrapped in left-to-right embedding marks, so the date and the time keep their order inside
    /// an Arabic sentence instead of swapping places around the space between them.
    /// </summary>
    private static string UploadedAt(DateTimeOffset? stamp) =>
        stamp is null ? "—" : "\u202A" + stamp.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + "\u202C";

    /// <summary>Version, compile time and commit, as one line he can quote when he reports a problem.</summary>
    private static string BuildStampText()
    {
        var version = UpdateService.CurrentVersion.ToString(3);
        if (!BuildStamp.Known) return version;
        return version + " · " + BuildStamp.TimeUtc!.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + " · " + BuildStamp.Commit;
    }

    private void OpenReleasePage()
    {
        try { Process.Start(new ProcessStartInfo(UpdateService.ReleasesPage) { UseShellExecute = true }); }
        catch (Exception error) { Error(error.Message); }
    }
}
