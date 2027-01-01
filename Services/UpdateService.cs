using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using GameLagDoctor.Core;

namespace GameLagDoctor.Services;

public enum UpdateState { NotChecked, Checking, UpToDate, Available, NoReleases, Failed, Unstamped }

/// <summary>One file attached to a release, as GitHub lists it.</summary>
public sealed record UpdateAsset(string Name, long SizeBytes, string DownloadUrl, DateTimeOffset? UploadedAt);

/// <summary>The outcome of one check. It carries what was read, never a guess.</summary>
public sealed record UpdateCheckResult(
    UpdateState State,
    string? Tag = null,
    string? Title = null,
    DateTimeOffset? PublishedAt = null,
    IReadOnlyList<UpdateAsset>? Assets = null,
    string? ReleaseUrl = null,
    string? Detail = null,
    DateTimeOffset? NewestUpload = null,
    string? NewestAsset = null)
{
    public static readonly UpdateCheckResult NotChecked = new(UpdateState.NotChecked);
}

/// <summary>
/// Checks this project's own release page for a newer build, by upload time rather than by version
/// number: it reads the newest published file's upload time and compares it with the moment this
/// build was compiled. A corrected file uploaded over the same version is therefore an update,
/// which is exactly the case a version comparison gets wrong.
///
/// It never downloads, runs or installs anything: without a code-signing certificate there is no
/// release file it could verify as signed, so it reports what it found, gives the release page, and
/// leaves the decision to him.
/// </summary>
public sealed class UpdateService
{
    private const string Owner = "besheer2027-ux";
    private const string Repository = "GameLagDoctor";
    // The published releases, newest first. The pre-releases are read too: while he is testing,
    // the corrected file lands on the pre-release tag, and that is the upload people have to be
    // told about. Only drafts are left out, because a draft is not published at all.
    private const string ReleaseList = "https://api.github.com/repos/" + Owner + "/" + Repository + "/releases?per_page=10";
    public const string ReleasesPage = "https://github.com/" + Owner + "/" + Repository + "/releases";

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        // GitHub rejects a request with no user agent, and asks API clients to identify themselves.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GameLagDoctor-update-check");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>
    /// The version of the running build. It is shown and kept for support; the update comparison
    /// does not use it, because two different builds can carry the same number.
    /// </summary>
    public static Version CurrentVersion =>
        Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 9, 4);

    /// <summary>
    /// Reads the newest published upload and compares it with this build's own stamp. Nothing is
    /// downloaded, run or installed. A release that cannot be read is a failure, and the window
    /// then says nothing at all: an unreachable GitHub is not evidence that an update exists.
    /// </summary>
    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellation = default)
    {
        if (!BuildStamp.Known)
            return new UpdateCheckResult(UpdateState.Unstamped, Detail: "this build carries no build stamp");

        var (document, _, error) = await GetJsonAsync(ReleaseList, cancellation).ConfigureAwait(false);
        if (document is null) return new UpdateCheckResult(UpdateState.Failed, Detail: error);

        ReleaseInfo? release;
        using (document) release = ReadNewestPublished(document.RootElement);
        if (release is null) return new UpdateCheckResult(UpdateState.NoReleases, Detail: "no published release");

        // The upload time is what is compared, so it is the newest asset's. A release with no files
        // falls back to when it was published, which is the same moment in practice.
        var newest = NewestAssetOf(release);
        var uploaded = newest?.UploadedAt ?? release.PublishedAt;
        if (uploaded is null)
            return new UpdateCheckResult(UpdateState.Failed, release.Tag, release.Title, release.PublishedAt,
                release.Assets, release.Url, "the release carries no upload time");

        var newer = UpdateDecision.IsNewer(uploaded, BuildStamp.TimeUtc);
        return new UpdateCheckResult(
            newer ? UpdateState.Available : UpdateState.UpToDate,
            release.Tag,
            release.Title,
            release.PublishedAt,
            release.Assets,
            release.Url,
            "this build " + (BuildStamp.TimeUtc?.ToString("u") ?? "no stamp") + ", newest upload " + uploaded.Value.ToString("u"),
            uploaded,
            newest?.Name);
    }

    /// <summary>What one release says, as far as this check needs it.</summary>
    private sealed record ReleaseInfo(
        string? Tag,
        string? Title,
        string? Url,
        DateTimeOffset? PublishedAt,
        IReadOnlyList<UpdateAsset> Assets,
        bool PreRelease);

    private static ReleaseInfo ReadRelease(JsonElement root)
    {
        var tag = root.TryGetProperty("tag_name", out var tagValue) ? tagValue.GetString() : null;
        var title = root.TryGetProperty("name", out var nameValue) ? nameValue.GetString() : null;
        var url = root.TryGetProperty("html_url", out var urlValue) ? urlValue.GetString() : ReleasesPage;
        var published = root.TryGetProperty("published_at", out var publishedValue) && publishedValue.TryGetDateTimeOffset(out var stamp)
            ? stamp
            : (DateTimeOffset?)null;
        var preRelease = root.TryGetProperty("prerelease", out var preValue) && preValue.ValueKind == JsonValueKind.True;

        var assets = new List<UpdateAsset>();
        if (root.TryGetProperty("assets", out var assetsValue) && assetsValue.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsValue.EnumerateArray())
            {
                var assetName = asset.TryGetProperty("name", out var assetNameValue) ? assetNameValue.GetString() : null;
                if (string.IsNullOrWhiteSpace(assetName)) continue;
                var size = asset.TryGetProperty("size", out var sizeValue) && sizeValue.TryGetInt64(out var bytes) ? bytes : 0;
                var download = asset.TryGetProperty("browser_download_url", out var downloadValue) ? downloadValue.GetString() : null;
                var uploaded = asset.TryGetProperty("updated_at", out var uploadedValue) && uploadedValue.TryGetDateTimeOffset(out var uploadedStamp)
                    ? uploadedStamp
                    : (DateTimeOffset?)null;
                assets.Add(new UpdateAsset(assetName!, size, download ?? string.Empty, uploaded));
            }
        }

        return new ReleaseInfo(tag, title, url ?? ReleasesPage, published, assets, preRelease);
    }

    /// <summary>
    /// The published release carrying the newest upload, drafts left out. Pre-releases count: the
    /// corrected file he is testing lands on the pre-release tag, and a build older than that upload
    /// has to be told about it. The choice is made on the same time the check compares, so the
    /// release it reports is the one that made the answer true.
    /// </summary>
    private static ReleaseInfo? ReadNewestPublished(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array) return null;
        ReleaseInfo? newest = null;
        var newestUpload = DateTimeOffset.MinValue;
        foreach (var element in root.EnumerateArray())
        {
            if (element.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            var release = ReadRelease(element);
            var upload = NewestAssetOf(release)?.UploadedAt ?? release.PublishedAt;
            if (upload is null || upload.Value <= newestUpload) continue;
            newestUpload = upload.Value;
            newest = release;
        }
        return newest;
    }

    /// <summary>The most recently uploaded file of one release, or null when it has none.</summary>
    private static UpdateAsset? NewestAssetOf(ReleaseInfo release) =>
        release.Assets.Where(asset => asset.UploadedAt.HasValue)
            .OrderByDescending(asset => asset.UploadedAt!.Value)
            .FirstOrDefault();

    /// <summary>
    /// One unauthenticated read. The status is returned as well as the document, because "there is
    /// no stable release yet" and "GitHub did not answer" are different answers and only the first
    /// one has a fallback.
    /// </summary>
    private static async Task<(JsonDocument? Document, HttpStatusCode Status, string? Error)> GetJsonAsync(
        string url, CancellationToken cancellation)
    {
        try
        {
            using var response = await Client.GetAsync(url, cancellation).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var reason = response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                    ? "GitHub is limiting requests from this address right now (" + (int)response.StatusCode + ")"
                    : "GitHub answered " + (int)response.StatusCode;
                return (null, response.StatusCode, reason);
            }

            var body = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
            return (JsonDocument.Parse(body), response.StatusCode, null);
        }
        catch (TaskCanceledException) { return (null, 0, "the request timed out"); }
        catch (HttpRequestException error) { return (null, 0, error.Message); }
        catch (JsonException error) { return (null, 0, "GitHub's answer could not be read: " + error.Message); }
        catch (Exception error) { return (null, 0, error.Message); }
    }
}
