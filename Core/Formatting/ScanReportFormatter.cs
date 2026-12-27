using System.Text;
using GameLagDoctor.Models;

namespace GameLagDoctor.Core.Formatting;

/// <summary>Renders a scan: the findings first, then the details the scan collected.</summary>
public static class ScanReportFormatter
{
    public static string Render(ScanReport report)
    {
        var sb = new StringBuilder();
        AppendFindings(sb, report.Critical, S.NeedsFixing);
        AppendFindings(sb, report.Warnings, S.WorthImproving);
        if (!report.HasProblems)
        {
            sb.AppendLine(S.NothingNeedsYourAttentionRightNow);
            sb.AppendLine();
        }

        if (report.Good.Count > 0)
        {
            sb.AppendLine(S.Fine);
            sb.AppendLine(S.ReportTableHeader);
            foreach (var finding in report.Good) sb.AppendLine(Loc.Format(S.ReportBulletGeneric, Loc.Format(finding.Key, finding.Args)));
            sb.AppendLine();
        }

        foreach (var note in report.Notes)
        {
            sb.AppendLine(Loc.Format(note.Key, note.Args));
            sb.AppendLine();
        }

        sb.AppendLine(S.Details);
        sb.AppendLine(S.ReportTableHeaderStrong);
        for (var index = 0; index < report.Sections.Count; index++)
        {
            if (index > 0) sb.AppendLine();
            sb.AppendLine(Loc.T(report.Sections[index].TitleKey));
            foreach (var line in report.Sections[index].Lines) sb.AppendLine(RenderLine(line));
        }
        return sb.ToString();
    }

    private static void AppendFindings(StringBuilder sb, IReadOnlyList<Finding> findings, string headingKey)
    {
        if (findings.Count == 0) return;
        sb.AppendLine(Loc.Format(headingKey, findings.Count));
        sb.AppendLine(S.ReportTableHeader);
        for (var index = 0; index < findings.Count; index++)
            sb.AppendLine($"{index + 1}. {Loc.Format(findings[index].Key, findings[index].Args)}");
        sb.AppendLine();
    }

    private static string RenderLine(ReportLine line)
    {
        var text = line.Key is null ? line.Literal ?? string.Empty : Loc.Format(line.Key, line.Args);
        return line.Style switch
        {
            ReportLineStyle.Bullet => Loc.Format(S.ReportBulletGeneric, text),
            ReportLineStyle.SubBullet => Loc.Format(S.ReportSubBulletGeneric, text),
            ReportLineStyle.Indented => Loc.Format(S.ReportIndented, text),
            _ => text
        };
    }
}
