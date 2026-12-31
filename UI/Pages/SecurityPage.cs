using System.Diagnostics;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Formatting;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
    private void BuildSecurity(FlowLayoutPanel body)
    {
        var health = Card(S.SecurityHealth);
        AddParagraph(health, S.ChecksDefenderTheFirewallWindowsUpdate);
        var securityReport = Report(S.SelectCheckSecurityToSeeThe, 340);
        Button securityCheck = null!;
        securityCheck = Action(S.CheckSecurity, async () =>
        {
            securityCheck.Enabled = false;
            securityCheck.Text = S.Checking;
            UseWaitCursor = true;
            SetStatus(S.CheckingSecurity);
            try
            {
                securityReport.Text = ScanReportFormatter.Render(await Task.Run(() => services.Diagnostics.ScanSecurity()));
                SetStatus(S.SecurityCheckFinished);
            }
            catch (Exception ex)
            {
                securityReport.Text = S.UnableToCompleteTheCheck + ex.Message;
                SetStatus(S.SecurityCheckFailed);
            }
            finally
            {
                UseWaitCursor = false;
                if (!securityCheck.IsDisposed)
                {
                    securityCheck.Enabled = true;
                    securityCheck.Text = S.CheckSecurity;
                }
            }
        });
        AddContent(health, securityCheck);
        // The report sat on the page background between two cards, which read as a stray text box.
        AddContent(health, securityReport);
        body.Controls.Add(health);

        var card = Card(S.MicrosoftDefender);
        AddParagraph(card, S.RunAQuickOrFullScan);
        var row = ButtonRow();
        row.Controls.Add(Action(S.QuickScan, () => StartDefenderScan(false)));
        row.Controls.Add(SecondaryAction(S.FullScan, () => StartDefenderScan(true)));
        row.Controls.Add(SecondaryAction(S.OpenWindowsSecurity, OpenSecurity));
        AddContent(card, row);
        body.Controls.Add(card);
    }

    private async void StartDefenderScan(bool full)
    {
        var type = full ? S.Full : S.Quick;
        if (MessageBox.Show(Loc.Format(S.StartAMicrosoftDefenderScan, type), "Microsoft Defender", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        // Finding MpCmdRun means walking Defender's platform folders, and starting it launches a
        // signed Microsoft binary: both take a moment, and neither belongs on the UI thread.
        try
        {
            await Task.Run(() => services.Defender.StartScan(full));
            SetStatus(S.DefenderScanLaunched);
        }
        catch (Exception ex) { Error(ex.Message); }
    }

    private void OpenSecurity()
    {
        try
        {
            Process.Start(new ProcessStartInfo("windowsdefender:") { UseShellExecute = true });
        }
        catch
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:windowsdefender") { UseShellExecute = true }); }
            catch (Exception ex) { Error(ex.Message); }
        }
    }
}
