using GameLagDoctor.Core;
using GameLagDoctor.Core.Formatting;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
    private void BuildDevice(FlowLayoutPanel body)
    {
        var report = Report(S.ReadingDeviceInformation);
        var card = Card(S.HardwareAndWindowsInventory);
        AddParagraph(card, S.ThisReportReadsTheHardwareAnd);
        AddContent(card, report);
        body.Controls.Add(card);
        _ = LoadReport(report, () => DeviceReportFormatter.Render(services.Hardware.ReadDeviceReport()));
    }
}
