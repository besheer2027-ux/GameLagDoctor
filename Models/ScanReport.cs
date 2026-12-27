namespace GameLagDoctor.Models;

/// <summary>
/// A scan result as data: findings carry a resource key and its arguments, so the
/// same scan can be rendered in English or Egyptian Arabic without rebuilding it.
/// </summary>
public sealed class ScanReport
{
    public List<Finding> Critical { get; } = new();
    public List<Finding> Warnings { get; } = new();
    public List<Finding> Good { get; } = new();
    public List<ScanSection> Sections { get; } = new();
    public List<Finding> Notes { get; } = new();

    public bool HasProblems => Critical.Count > 0 || Warnings.Count > 0;
}

public sealed record Finding(string Key, params object?[] Args);

public sealed class ScanSection
{
    public ScanSection(string titleKey) => TitleKey = titleKey;
    public string TitleKey { get; }
    public List<ReportLine> Lines { get; } = new();
}

public enum ReportLineStyle { Plain, Bullet, SubBullet, Indented }

public sealed class ReportLine
{
    public ReportLineStyle Style { get; init; } = ReportLineStyle.Plain;
    public string? Key { get; init; }
    public object?[] Args { get; init; } = Array.Empty<object?>();
    public string? Literal { get; init; }

    public static ReportLine Text(string literal, ReportLineStyle style = ReportLineStyle.Plain) =>
        new() { Literal = literal, Style = style };

    public static ReportLine FromKey(string key, params object?[] args) =>
        new() { Key = key, Args = args };

    public static ReportLine Bullet(string key, params object?[] args) =>
        new() { Key = key, Args = args, Style = ReportLineStyle.Bullet };

    public static ReportLine SubBullet(string key, params object?[] args) =>
        new() { Key = key, Args = args, Style = ReportLineStyle.SubBullet };
}
