using System.Globalization;
using System.Reflection;

namespace GameLagDoctor.Core;

/// <summary>
/// What this build is: the moment it was compiled and the commit it came from, stamped into the
/// assembly by the project file at compile time.
///
/// The update check compares the newest upload on the release page against <see cref="TimeUtc"/>,
/// not against a version number. That is the whole point of the stamp: a corrected file can be
/// uploaded over the same version, and comparing version numbers then tells someone running the
/// old file that he is current.
/// </summary>
public static class BuildStamp
{
    public const string Unknown = "unknown";

    /// <summary>When this build was compiled, in UTC, or null when the stamp is missing.</summary>
    public static DateTimeOffset? TimeUtc { get; } = Parse(Read("BuildTimeUtc"));

    /// <summary>The short commit this build came from, or "unknown" when it was built outside a checkout.</summary>
    public static string Commit { get; } =
        Read("BuildCommit") is { Length: > 0 } commit && !commit.Equals(Unknown, StringComparison.OrdinalIgnoreCase)
            ? commit
            : Unknown;

    /// <summary>
    /// False only for a build with no stamp at all. The update check then says nothing rather than
    /// guessing, because without a stamp there is nothing to compare an upload against.
    /// </summary>
    public static bool Known => TimeUtc.HasValue;

    private static DateTimeOffset? Parse(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var stamp)
            ? stamp
            : null;

    private static string? Read(string key) =>
        typeof(BuildStamp).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == key)?.Value;
}
