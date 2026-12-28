using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Formatting;

namespace GameLagDoctor.Services;

/// <summary>
/// The optional AI assistant. It talks to Google's Gemini API directly from the user's PC with
/// the user's own key: no server in between, nothing collected, and the model only ever returns
/// text the user reads. No command from a model is executed.
/// </summary>
public sealed class AiAdvisorService
{
    public const int DailyFreeLimit = 15;
    private const string PrimaryModel = "gemini-3.5-flash-lite";
    private static readonly string[] FallbackModels = { "gemini-3.1-flash-lite", "gemini-2.5-flash-lite", "gemini-3-flash-preview" };
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };

    /// <summary>Model instructions. Sent to Google, never shown as UI text.</summary>
    private const string SystemInstruction =
        "You are the assistant inside GameLagDoctor, a Windows performance app. " +
        "The user's device data follows. Answer in the language of the question (Egyptian Arabic if it is Arabic), short and concrete. " +
        "Rules: never suggest anything dangerous or unsupported (no disabling Windows services, no registry hacks, no overclocking, no driver edits). " +
        "When asked to analyse the device, give at most 5 numbered actions ordered by impact, and tie each one to a real number from the data. " +
        "Say plainly when something is already fine. Do not invent measurements that are not in the data.";

    private readonly HardwareInfoService hardware;
    private readonly ProcessCatalogService processCatalog;
    private readonly NetworkTuningService network;

    public AiAdvisorService(HardwareInfoService hardware, ProcessCatalogService processCatalog, NetworkTuningService network)
    {
        this.hardware = hardware;
        this.processCatalog = processCatalog;
        this.network = network;
    }

    private sealed class Usage
    {
        public string Date { get; set; } = "";
        public int Count { get; set; }
    }

    public bool HasKey => !string.IsNullOrWhiteSpace(LoadKey());

    public string MaskedKey()
    {
        var key = LoadKey();
        if (string.IsNullOrWhiteSpace(key)) return "";
        return key!.Length <= 8 ? "••••" : key[..4] + "••••" + key[^4..];
    }

    public void SaveKey(string key)
    {
        key = (key ?? "").Trim();
        if (key.Length < 20) throw new InvalidOperationException(S.ThatKeyIsTooShortCopy);
        AppPaths.EnsureLocalFolder();
        var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(AppPaths.AiKeyFile, protectedBytes);
    }

    public void ClearKey()
    {
        try { if (File.Exists(AppPaths.AiKeyFile)) File.Delete(AppPaths.AiKeyFile); } catch { }
    }

    private string? LoadKey()
    {
        try
        {
            if (!File.Exists(AppPaths.AiKeyFile)) return null;
            var raw = ProtectedData.Unprotect(File.ReadAllBytes(AppPaths.AiKeyFile), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(raw);
        }
        catch { return null; }
    }

    public int UsedToday()
    {
        var usage = ReadUsage();
        return usage.Date == DateTime.Now.ToString("yyyy-MM-dd") ? usage.Count : 0;
    }

    public int RemainingToday() => Math.Max(0, DailyFreeLimit - UsedToday());

    private static Usage ReadUsage()
    {
        try
        {
            if (File.Exists(AppPaths.AiUsageFile))
            {
                var usage = JsonSerializer.Deserialize<Usage>(File.ReadAllText(AppPaths.AiUsageFile));
                if (usage is not null) return usage;
            }
        }
        catch { }
        return new Usage();
    }

    private static void WriteUsage(Usage usage)
    {
        try
        {
            AppPaths.EnsureLocalFolder();
            File.WriteAllText(AppPaths.AiUsageFile, JsonSerializer.Serialize(usage));
        }
        catch { }
    }

    private void CountUse()
    {
        var usage = ReadUsage();
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (usage.Date != today)
        {
            usage.Date = today;
            usage.Count = 0;
        }
        usage.Count++;
        WriteUsage(usage);
    }

    /// <summary>Everything that will be sent, so the user can read it before pressing send.</summary>
    public string BuildContext()
    {
        var builder = new StringBuilder();
        try
        {
            var report = DeviceReportFormatter.Render(hardware.ReadDeviceReport());
            if (report.Length > 5000) report = report[..5000];
            builder.AppendLine(report);
        }
        catch { }
        try
        {
            builder.AppendLine(S.AiContextTopProcesses);
            foreach (var process in processCatalog.GetRunningUserProcesses().OrderByDescending(item => item.MemoryMb).Take(10))
                builder.AppendLine(Loc.Format(S.AiContextProcess, process.Name, process.MemoryMb, process.Id));
        }
        catch { }
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(item => item.DriveType == DriveType.Fixed && item.IsReady))
                builder.AppendLine(Loc.Format(S.AiContextDrive, drive.Name, drive.AvailableFreeSpace / 1024.0 / 1024 / 1024, drive.TotalSize / 1024.0 / 1024 / 1024));
        }
        catch { }
        try
        {
            var stats = network.Measure(3, network.PickTarget(), null, CancellationToken.None);
            builder.AppendLine(Loc.Format(S.AiContextNetwork, stats.Avg, stats.Jitter, stats.LossPct));
        }
        catch { }
        return builder.ToString();
    }

    /// <summary>Asks the model. Returns the answer text, or throws with a message the user can read.</summary>
    public async Task<string> AskAsync(string question, CancellationToken token)
    {
        var key = LoadKey();
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException(S.NoSavedKeyAddYourGoogle);
        if (RemainingToday() <= 0) throw new InvalidOperationException(Loc.Format(S.YouHaveUsedTodaySQuestions, DailyFreeLimit));

        var context = await Task.Run(BuildContext).ConfigureAwait(true);
        var payload = new
        {
            systemInstruction = new { parts = new[] { new { text = SystemInstruction + "\n\n--- DEVICE DATA ---\n" + context } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = question } } } },
            generationConfig = new { temperature = 0.3, maxOutputTokens = 900 }
        };
        var body = JsonSerializer.Serialize(payload);

        foreach (var model in new[] { PrimaryModel }.Concat(FallbackModels))
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent");
            // The key goes in a header, never in the URL: a URL can end up in an exception message,
            // a log line or a crash report, and the key would travel with it.
            request.Headers.TryAddWithoutValidation("x-goog-api-key", key);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            HttpResponseMessage response;
            try { response = await Http.SendAsync(request, token).ConfigureAwait(false); }
            catch (TaskCanceledException) { throw new InvalidOperationException(S.TheRequestTookTooLongTry); }
            catch (HttpRequestException) { throw new InvalidOperationException(S.NoInternetConnectionCheckYourNetwork); }

            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) continue;
                if (!response.IsSuccessStatusCode) throw new InvalidOperationException(Explain(response.StatusCode, text));
                CountUse();
                return ExtractAnswer(text);
            }
        }
        throw new InvalidOperationException(S.GoogleModelsAreNotAvailableOn);
    }

    private static string ExtractAnswer(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
            {
                var parts = candidates[0].GetProperty("content").GetProperty("parts");
                var builder = new StringBuilder();
                foreach (var part in parts.EnumerateArray())
                    if (part.TryGetProperty("text", out var value)) builder.AppendLine(value.GetString());
                var answer = builder.ToString().Trim();
                if (answer.Length > 0) return answer;
            }
            if (document.RootElement.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out var reason))
                return Loc.Format(S.TheModelDeclinedThisQuestion, reason.GetString() ?? string.Empty);
        }
        catch { }
        return S.GoogleRepliedButTheAnswerCould;
    }

    private static string Explain(HttpStatusCode status, string body)
    {
        var detail = body.Length > 400 ? body[..400] : body;
        return status switch
        {
            HttpStatusCode.BadRequest when detail.Contains("API_KEY_INVALID", StringComparison.OrdinalIgnoreCase) || detail.Contains("API key not valid", StringComparison.OrdinalIgnoreCase)
                => S.TheKeyIsNotValidRemove,
            HttpStatusCode.BadRequest => Loc.Format(S.GoogleRejectedTheRequest, detail),
            HttpStatusCode.Forbidden => S.TheKeyIsNotEnabledOr,
            HttpStatusCode.TooManyRequests => S.YouHitTheRateLimitFor,
            HttpStatusCode.Unauthorized => S.GoogleRejectedTheKeyRemoveIt,
            HttpStatusCode.ServiceUnavailable => S.GoogleIsBusyRightNowTry,
            _ => Loc.Format(S.GoogleReturnedAnError, (int)status)
        };
    }
}
