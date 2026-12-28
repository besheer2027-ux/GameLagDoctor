using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace GameLagDoctor.Services;

public enum UpdateState { NotChecked, Checking, UpToDate, Available, NoReleases, Failed }

/// <summary>One file attached to a release, as GitHub lists it.</summary>
public sealed record UpdateAsset(string Name, long SizeBytes, string DownloadUrl);

/// <summary>The outcome of one check. It carries what was read, never a guess.</summary>
public sealed record UpdateCheckResult(
    UpdateState State,
    string? Tag = null,
    string? Title = null,
    DateTimeOffset? PublishedAt = null,
    IReadOnlyList<UpdateAsset>? Assets = null,
    string? ReleaseUrl = null,
    string? Detail = null)
{
    public static readonly UpdateCheckResult NotChecked = new(UpdateState.NotChecked);
}

/// <summary>
/// Checks this project's own GitHub releases for a newer version. It never downloads, runs or
/// installs anything: without a code-signing certificate there is no release file it could verify
/// as signed, so it reports what it found, gives the release page, and leaves the decision to him.
/// When a certificate exists, the same check can verify the asset's signature before offering it.
/// </summary>
public sealed class UpdateService
{
    private const string Owner = "besheer2027-ux";
    private const string Repository = "GameLagDoctor";
    private const string LatestRelease = "https://api.github.com/repos/" + Owner + "/" + Repository + "/releases/latest";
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

    /// <summary>The version of the running build, from the assembly the app was compiled into.</summary>
    public static Version CurrentVersion =>
        Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 9, 1);

    /// <summary>
    /// False until a code-signing certificate exists: with no certificate there is no signature to
    /// check, so the app must not pretend it verified a download.
    /// </summary>
    public bool CanVerifySignature => false;

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellation = default)
    {
        try
        {
            using var response = await Client.GetAsync(LatestRelease, cancellation).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new UpdateCheckResult(UpdateState.NoReleases, Detail: "no published release");
            if (response.StatusCode == HttpStatusCode.Forbidden || response.StatusCode == HttpStatusCode.TooManyRequests)
                return new UpdateCheckResult(UpdateState.Failed, Detail: "GitHub is limiting requests from this address right now (" + (int)response.StatusCode + ")");
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateState.Failed, Detail: "GitHub answered " + (int)response.StatusCode);

            var body = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagValue) ? tagValue.GetString() : null;
            var title = root.TryGetProperty("name", out var nameValue) ? nameValue.GetString() : null;
            var url = root.TryGetProperty("html_url", out var urlValue) ? urlValue.GetString() : ReleasesPage;
            DateTimeOffset? published = root.TryGetProperty("published_at", out var publishedValue) && publishedValue.TryGetDateTimeOffset(out var stamp)
                ? stamp
                : null;

            var assets = new List<UpdateAsset>();
            if (root.TryGetProperty("assets", out var assetsValue) && assetsValue.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsValue.EnumerateArray())
                {
                    var assetName = asset.TryGetProperty("name", out var assetNameValue) ? assetNameValue.GetString() : null;
                    if (string.IsNullOrWhiteSpace(assetName)) continue;
                    var size = asset.TryGetProperty("size", out var sizeValue) && sizeValue.TryGetInt64(out var bytes) ? bytes : 0;
                    var download = asset.TryGetProperty("browser_download_url", out var downloadValue) ? downloadValue.GetString() : null;
                    assets.Add(new UpdateAsset(assetName!, size, download ?? string.Empty));
                }
            }

            if (!TryReadVersion(tag, out var releaseVersion))
                return new UpdateCheckResult(UpdateState.Failed, tag, title, published, assets, url,
                    "the release tag could not be read as a version: " + (tag ?? "(none)"));

            var newer = releaseVersion > CurrentVersion;
            return new UpdateCheckResult(
                newer ? UpdateState.Available : UpdateState.UpToDate,
                tag,
                title,
                published,
                assets,
                url,
                newer ? null : "this build is " + CurrentVersion);
        }
        catch (TaskCanceledException) { return new UpdateCheckResult(UpdateState.Failed, Detail: "the request timed out"); }
        catch (HttpRequestException error) { return new UpdateCheckResult(UpdateState.Failed, Detail: error.Message); }
        catch (JsonException error) { return new UpdateCheckResult(UpdateState.Failed, Detail: "GitHub's answer could not be read: " + error.Message); }
        catch (Exception error) { return new UpdateCheckResult(UpdateState.Failed, Detail: error.Message); }
    }

    /// <summary>Reads "v1.10.2", "1.10" or "release-1.10.2" as a comparable version.</summary>
    private static bool TryReadVersion(string? tag, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var digits = new string(tag.SkipWhile(character => !char.IsDigit(character)).TakeWhile(character => char.IsDigit(character) || character == '.').ToArray()).TrimEnd('.');
        if (string.IsNullOrEmpty(digits)) return false;
        var parts = digits.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var numbers = new List<int>();
        foreach (var part in parts)
        {
            if (!int.TryParse(part, out var number)) break;
            numbers.Add(number);
        }
        if (numbers.Count == 0) return false;
        while (numbers.Count < 3) numbers.Add(0);
        version = new Version(numbers[0], numbers[1], numbers[2]);
        return true;
    }
}
