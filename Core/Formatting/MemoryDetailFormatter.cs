using System.Text;
using GameLagDoctor.Models;

namespace GameLagDoctor.Core.Formatting;

/// <summary>Renders the deeper RAM reading, including the plain-language authenticity hints.</summary>
public static class MemoryDetailFormatter
{
    public static string Render(MemoryDetail detail)
    {
        var sb = new StringBuilder();
        sb.AppendLine(S.MemoryDetailTitle);
        sb.AppendLine(S.ReportTableHeader);
        if (!detail.Read)
        {
            sb.AppendLine(S.MemoryDetailUnavailable);
            return sb.ToString();
        }

        foreach (var module in detail.Modules)
        {
            sb.AppendLine(Loc.Format(S.MemoryDetailModule,
                module.Slot,
                module.CapacityGb,
                TypeLabel(module),
                FormFactorLabel(module),
                module.Manufacturer ?? string.Empty,
                module.PartNumber ?? string.Empty,
                module.RatedMhz ?? "-",
                module.RunningMhz ?? "-"));
        }

        if (detail.Brands.Count > 1) sb.AppendLine(Loc.Format(S.MemoryDetailMixedBrands, string.Join(", ", detail.Brands)));
        if (detail.SameModelAcrossModules && detail.ModuleCount > 1) sb.AppendLine(S.MemoryDetailSameModel);

        sb.AppendLine();
        if (detail.Flags.Count == 0)
        {
            sb.AppendLine(S.MemoryDetailAllGood);
        }
        else
        {
            sb.AppendLine(S.MemoryDetailFlagsHeader);
            foreach (var flag in detail.Flags) sb.AppendLine(Loc.Format(S.MemoryFlagLine, RenderFlag(flag)));
        }
        sb.AppendLine(S.MemoryDetailDisclaimer);
        return sb.ToString();
    }

    private static string RenderFlag(MemoryFlag flag) => flag.Kind switch
    {
        MemoryFlagKind.NoBrand => Loc.Format(S.MemoryFlagNoBrand, flag.Slot),
        MemoryFlagKind.NoPartNumber => Loc.Format(S.MemoryFlagNoPart, flag.Slot),
        MemoryFlagKind.UnexpectedPartPattern => Loc.Format(S.MemoryFlagPartPattern, flag.Slot, flag.PartNumber ?? string.Empty, flag.Manufacturer ?? string.Empty),
        MemoryFlagKind.RunningBelowRated => Loc.Format(S.MemoryFlagSlowSpeed, flag.Slot, flag.RunningMhz, flag.RatedMhz),
        _ => string.Empty
    };

    private static string TypeLabel(MemoryModuleDetail module) =>
        !string.IsNullOrEmpty(module.TypeName) ? module.TypeName
        : module.TypeCode != 0 ? Loc.Format(S.MemoryTypeNumber, module.TypeCode)
        : S.MemoryTypeUnknown;

    private static string FormFactorLabel(MemoryModuleDetail module) =>
        !string.IsNullOrEmpty(module.FormFactorName) ? module.FormFactorName
        : module.FormFactorCode != 0 ? Loc.Format(S.MemoryFormFactorNumber, module.FormFactorCode)
        : S.MemoryTypeUnknown;
}
