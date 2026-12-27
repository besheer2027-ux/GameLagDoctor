using System.Text;
using GameLagDoctor.Models;

namespace GameLagDoctor.Core.Formatting;

/// <summary>Renders the overclocking compatibility check. It reports only; nothing is changed.</summary>
public static class TuningCompatibilityFormatter
{
    public static string Render(TuningCompatibilityReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine(S.OVERCLOCKSUPPORTRESULT);
        sb.AppendLine($"{S.CPU}: {CpuSummary(report.CpuVerdict)}");
        foreach (var gpu in report.GpuVerdicts)
            sb.AppendLine($"{gpu.Name}: {(gpu.Verdict == GpuTuningVerdict.AmdSupportNotVerified ? S.SUPPORTNOTVERIFIED : S.NOTAVAILABLEInThisBuild)}");

        sb.AppendLine();
        sb.AppendLine(S.DetectedHardware);
        sb.AppendLine($"{S.DetectedSystem}: {report.SystemManufacturer ?? S.ReportUnknown} {report.SystemModel}".Trim());
        sb.AppendLine($"{S.Processor}: {report.CpuName}");
        sb.AppendLine($"{S.GraphicsAdapters}: {(report.GraphicsAdapters.Count == 0 ? S.NotDetected : string.Join("; ", report.GraphicsAdapters))}");
        sb.AppendLine($"{S.BIOS}: {report.BiosVendor ?? S.ReportUnknown} {report.BiosVersion}".Trim());
        sb.AppendLine();
        sb.AppendLine(S.CompatibilityDetails);

        sb.AppendLine(CpuDetail(report.CpuVerdict));
        foreach (var gpu in report.GpuVerdicts)
        {
            sb.AppendLine($"{S.GPU}: {gpu.Name}");
            sb.AppendLine(GpuDetail(gpu.Verdict));
        }

        sb.AppendLine();
        sb.AppendLine(S.ResultTheAppMakesNoClock);
        return sb.ToString();
    }

    private static string CpuSummary(CpuTuningVerdict verdict) => verdict switch
    {
        CpuTuningVerdict.LockedIntelModel => S.NOTSUPPORTEDLockedIntelModel,
        _ => S.NOTAVAILABLEInThisBuildHardware
    };

    private static string CpuDetail(CpuTuningVerdict verdict) => verdict switch
    {
        CpuTuningVerdict.LockedIntelModel => S.CPUNOTSUPPORTEDForIntelXTU,
        CpuTuningVerdict.IntelXtuWithoutAdapter => S.CPUPOTENTIALLYSUPPORTEDByIntelXTU,
        CpuTuningVerdict.AmdWithoutVerifiedInterface => S.CPUSUPPORTNOTVERIFIEDACompatible,
        _ => S.CPUNOTSUPPORTEDByAVerified
    };

    private static string GpuDetail(GpuTuningVerdict verdict) => verdict switch
    {
        GpuTuningVerdict.AmdSupportNotVerified => S.StatusSUPPORTNOTVERIFIEDADLXAnd,
        GpuTuningVerdict.NoVerifiedIntelAdapter => S.StatusNOTSUPPORTEDByAVerified,
        GpuTuningVerdict.NoVerifiedVendorAdapter => S.StatusNOTSUPPORTEDByAVerified2,
        _ => S.StatusNOTAVAILABLEInThisBuild
    };
}
