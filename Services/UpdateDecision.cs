namespace GameLagDoctor.Services;

/// <summary>
/// The one comparison the update check makes, kept apart from the network and from the window so
/// it can be read and run on its own: is the newest thing on the release page later than the moment
/// this build was compiled?
/// </summary>
public static class UpdateDecision
{
    /// <summary>
    /// How far apart a build's own stamp and the upload of that same build may be. The stamp is
    /// taken when the compiler runs, and the file reaches the release page minutes later, so a build
    /// downloaded right after it was published must not announce itself as an update. Anything
    /// uploaded later than this window is a real, separate upload.
    /// </summary>
    public static readonly TimeSpan UploadGrace = TimeSpan.FromMinutes(30);

    /// <summary>True when the published upload is later than this build by more than the grace window.</summary>
    public static bool IsNewer(DateTimeOffset? uploadedUtc, DateTimeOffset? buildUtc, TimeSpan? grace = null)
    {
        if (uploadedUtc is null || buildUtc is null) return false;
        return uploadedUtc.Value - buildUtc.Value > (grace ?? UploadGrace);
    }
}
