using System.Diagnostics;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Formatting;
using GameLagDoctor.Models;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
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
        for (var core = 2; core < Environment.ProcessorCount; core++) corePicker.Items.Add(Loc.Format(S.Cores, core));
        corePicker.SelectedIndex = 0;
        var coreState = new Label { AutoSize = true, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 6, 0, 6) };
        var currentLimit = services.Performance.CurrentCoreLimit();
        coreState.Text = currentLimit is int limited
            ? Loc.Format(S.WindowsIsCurrentlyLimitedToOf, limited, Environment.ProcessorCount)
            : Loc.Format(S.WindowsIsUsingAllCoresRight, Environment.ProcessorCount);
        if (currentLimit is int preset)
        {
            var index = preset - 1;
            if (index >= 0 && index < corePicker.Items.Count) corePicker.SelectedIndex = index;
        }
        var coreRow = ButtonRow();
        var coreApply = Action(S.ApplyCoreSetting, () =>
        {
            try
            {
                int? wanted = corePicker.SelectedIndex <= 0 ? null : corePicker.SelectedIndex + 1;
                services.Performance.SetCoreLimit(wanted);
                coreState.Text = wanted is int selected
                    ? Loc.Format(S.WindowsWillUseOfCoresAfter, selected, Environment.ProcessorCount)
                    : Loc.Format(S.WindowsWillGoBackToAll, Environment.ProcessorCount);
                MessageBox.Show(S.SavedRestartWindowsForTheChange, "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { Error(S.CouldNotChangeTheCoreSetting + ex.Message); }
        });
        coreRow.Controls.Add(coreApply);
        coreRow.Controls.Add(corePicker);
        var stayReady = new CheckBox { Text = S.KeepEveryCoreReadyWhileI, AutoSize = true, ForeColor = MainText, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 8, 0, 8) };
        stayReady.CheckedChanged += (_, _) =>
        {
            try
            {
                if (stayReady.Checked) services.Performance.ApplyCpuScheduling();
                else services.Performance.RestoreCpuSchedulingNow();
                SetStatus(stayReady.Checked ? S.CoresAreKeptReadyStopRestores : S.CoreParkingReturnedToTheWindows);
            }
            catch (Exception ex) { Error(ex.Message); }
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
        row.Controls.Add(SecondaryAction(S.StopAndRestore, StopGameSession));
        AddContent(session, list);
        AddContent(session, row);
        body.Controls.Add(session);
        RefreshProcessList(list);
    }

    private void StartGameSession(ListView list)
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
                CloseProcesses(checkedEntries);
            }

            services.Performance.EnableBestPerformance();
            var results = services.Performance.Apply(target, preferGpu: true);
            SetStatus(Loc.Format(S.PerformanceSessionActive, target.Name));
            MessageBox.Show(string.Join(Environment.NewLine, results.Select(message => message.Render())), "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { Error(ex.Message); }
    }

    private void StopGameSession()
    {
        try
        {
            services.Performance.Restore();
            SetStatus(S.PreviousPerformanceSettingsRestored);
        }
        catch (Exception ex) { Error(ex.Message); }
    }

    private void RefreshProcessList(ListView list)
    {
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var info in services.ProcessCatalog.GetRunningUserProcesses())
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

    private void CloseCheckedApps(ListView list)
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
        CloseProcesses(entries);
        RefreshProcessList(list);
    }

    private bool CloseProcesses(IReadOnlyCollection<ProcessInfoItem> entries)
    {
        var failures = services.ProcessCatalog.Close(entries);
        if (failures.Count > 0)
            MessageBox.Show(S.SomeApplicationsCouldNotBeClosed + string.Join("\r\n", failures), "GameLagDoctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return failures.Count == 0;
    }
}
