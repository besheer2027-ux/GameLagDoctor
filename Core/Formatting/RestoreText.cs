namespace GameLagDoctor.Core.Formatting;

/// <summary>
/// One place that turns a restore's failure count into the sentence he reads, with a singular form:
/// "1 setting could not be put back" is on screen whenever a single value fails, so it has to read
/// correctly.
/// </summary>
public static class RestoreText
{
    public static string Remaining(int count) =>
        count == 1 ? S.RestoreIncompleteOne : Loc.Format(S.RestoreIncomplete, count);
}
