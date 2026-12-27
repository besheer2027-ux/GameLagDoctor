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
        cards.Controls.Add(Metric(S.CPULoad, cpuNumber, S.LiveProcessorUsage, "◉"), 0, 0);
        cards.Controls.Add(Metric(S.Memory, ramNumber, S.RAMCurrentlyInUse, "▤"), 1, 0);
        cards.Controls.Add(Metric(S.System,
            new Label { Text = Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit", Font = new Font("Segoe UI", 28, FontStyle.Bold), ForeColor = accent, AutoSize = true },
            $"{Environment.ProcessorCount} {S.LogicalProcessors}", "▣"), 2, 0);
        body.Controls.Add(cards);

        var overview = Card(S.YourDeviceAtAGlance);
        AddParagraph(overview, S.GameLagDoctorBringsSystemInformationHealthChecks);
        var actions = new FlowLayoutPanel { AutoSize = true, BackColor = CardColor, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 8, 0, 0) };
        actions.Controls.Add(Action(S.ViewDeviceDetails, () => ShowPage("device")));
        actions.Controls.Add(Action(S.RunDiagnostics, () => ShowPage("diagnostics")));
        actions.Controls.Add(Action(S.GamingSettings, () => ShowPage("boost")));
        AddContent(overview, actions);
        body.Controls.Add(overview);

        var info = Card(S.AboutPerformanceLimits);
        AddParagraph(info, S.WindowsPowerAndGPUPreferencesCan);
        body.Controls.Add(info);
    }
}
