using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace GameLagDoctor;

/// <summary>
/// Optional AI assistant. It talks to Google's Gemini API directly from the user's PC with the
/// user's own key: there is no server of ours in the middle, nothing is collected, and the model
/// only ever returns text that the user reads. No command from a model is executed.
/// </summary>
internal static class AiAdvisor
{
    public const int DailyFreeLimit = 15;
    private const string PrimaryModel = "gemini-3.5-flash-lite";
    private static readonly string[] FallbackModels = { "gemini-3.1-flash-lite", "gemini-2.5-flash-lite", "gemini-3-flash-preview" };
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(45) };

    private static readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameLagDoctor");
    private static readonly string keyPath = Path.Combine(folder, "ai-key.bin");
    private static readonly string usagePath = Path.Combine(folder, "ai-usage.json");

    private sealed class Usage { public string Date { get; set; } = ""; public int Count { get; set; } }

    public static bool HasKey { get { var key = LoadKey(); return !string.IsNullOrWhiteSpace(key); } }

    public static string MaskedKey()
    {
        var key = LoadKey();
        if (string.IsNullOrWhiteSpace(key)) return "";
        return key!.Length <= 8 ? "••••" : key[..4] + "••••" + key[^4..];
    }

    public static void SaveKey(string key)
    {
        key = (key ?? "").Trim();
        if (key.Length < 20) throw new InvalidOperationException(T("That key is too short. Copy it whole from Google AI Studio.", "المفتاح قصير جدًا. انسخه كامل من Google AI Studio."));
        Directory.CreateDirectory(folder);
        var bytes = Encoding.UTF8.GetBytes(key);
        var protectedBytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(keyPath, protectedBytes);
    }

    public static void ClearKey()
    {
        try { if (File.Exists(keyPath)) File.Delete(keyPath); } catch { }
    }

    private static string? LoadKey()
    {
        try
        {
            if (!File.Exists(keyPath)) return null;
            var raw = ProtectedData.Unprotect(File.ReadAllBytes(keyPath), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(raw);
        }
        catch { return null; }
    }

    private static Usage ReadUsage()
    {
        try
        {
            if (File.Exists(usagePath))
            {
                var usage = JsonSerializer.Deserialize<Usage>(File.ReadAllText(usagePath));
                if (usage != null) return usage;
            }
        }
        catch { }
        return new Usage();
    }

    private static void WriteUsage(Usage usage)
    {
        try { Directory.CreateDirectory(folder); File.WriteAllText(usagePath, JsonSerializer.Serialize(usage)); } catch { }
    }

    public static int UsedToday()
    {
        var usage = ReadUsage();
        return usage.Date == DateTime.Now.ToString("yyyy-MM-dd") ? usage.Count : 0;
    }

    public static int RemainingToday() => Math.Max(0, DailyFreeLimit - UsedToday());

    private static void CountUse()
    {
        var usage = ReadUsage();
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (usage.Date != today) { usage.Date = today; usage.Count = 0; }
        usage.Count++;
        WriteUsage(usage);
    }

    /// <summary>Everything that will be sent, so the user can read it before pressing send.</summary>
    public static string BuildContext()
    {
        var sb = new StringBuilder();
        try
        {
            var report = SystemInspector.GetDeviceReport();
            if (report.Length > 5000) report = report[..5000];
            sb.AppendLine(report);
        }
        catch { }
        try
        {
            sb.AppendLine("Top processes by memory:");
            foreach (var process in SystemInspector.GetRunningUserProcesses().OrderByDescending(item => item.MemoryMb).Take(10))
                sb.AppendLine($"- {process.Name}: {process.MemoryMb:0} MB (pid {process.Id})");
        }
        catch { }
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
                sb.AppendLine($"Drive {drive.Name}: {drive.AvailableFreeSpace / 1024.0 / 1024 / 1024:0.0} GB free of {drive.TotalSize / 1024.0 / 1024 / 1024:0.0} GB");
        }
        catch { }
        try
        {
            var stats = NetworkTuning.Measure(3, NetworkTuning.PickTarget(), null, CancellationToken.None);
            sb.AppendLine($"Network: avg ping {stats.Avg:0} ms, jitter {stats.Jitter:0} ms, loss {stats.LossPct:0.0}%");
        }
        catch { }
        return sb.ToString();
    }

    private static string T(string en, string ar) => AppLanguage.IsEnglish ? en : ar;

    private static string SystemInstruction() =>
        "You are the assistant inside GameLagDoctor, a Windows performance app. " +
        "The user's device data follows. Answer in the language of the question (Egyptian Arabic if it is Arabic), short and concrete. " +
        "Rules: never suggest anything dangerous or unsupported (no disabling Windows services, no registry hacks, no overclocking, no driver edits). " +
        "When asked to analyse the device, give at most 5 numbered actions ordered by impact, and tie each one to a real number from the data. " +
        "Say plainly when something is already fine. Do not invent measurements that are not in the data.";

    /// <summary>Asks the model. Returns the answer text, or throws with a user-facing Arabic message.</summary>
    public static async Task<string> AskAsync(string question, CancellationToken token)
    {
        var key = LoadKey();
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException(T("No saved key. Add your Google AI Studio key first.", "مفيش مفتاح محفوظ. حط مفتاح Google AI Studio الأول."));
        if (RemainingToday() <= 0) throw new InvalidOperationException(T($"You have used today's {DailyFreeLimit} questions. The limit resets tomorrow, or enable billing on your Google account.", $"خلصت الـ {DailyFreeLimit} سؤال بتوع النهاردة. الحد بيرجع بكرة، أو فعّل الدفع في حساب جوجل."));

        var context = await Task.Run(BuildContext).ConfigureAwait(true);
        var payload = new
        {
            systemInstruction = new { parts = new[] { new { text = SystemInstruction() + "\n\n--- DEVICE DATA ---\n" + context } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = question } } } },
            generationConfig = new { temperature = 0.3, maxOutputTokens = 900 }
        };
        var body = JsonSerializer.Serialize(payload);

        foreach (var model in new[] { PrimaryModel }.Concat(FallbackModels))
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={Uri.EscapeDataString(key!)}");
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            HttpResponseMessage response;
            try { response = await http.SendAsync(request, token).ConfigureAwait(false); }
            catch (TaskCanceledException) { throw new InvalidOperationException(T("The request took too long. Try again, and give it a moment if your connection is weak.", "الطلب خد وقت أطول من المسموح. جرّب تاني، ولو النت ضعيف استنى شوية.")); }
            catch (HttpRequestException) { throw new InvalidOperationException(T("No internet connection. Check your network and try again.", "مفيش اتصال بالإنترنت. اتأكد من الشبكة وجرّب تاني.")); }

            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) continue; // model not available on this key; try the next
                if (!response.IsSuccessStatusCode) throw new InvalidOperationException(Explain(response.StatusCode, text));
                CountUse();
                return ExtractAnswer(text);
            }
        }
        throw new InvalidOperationException(T("Google models are not available on this key. Make sure the key is from Google AI Studio and the Generative Language API is enabled.", "موديلات جوجل مش متاحة على المفتاح ده. اتأكد إن المفتاح من Google AI Studio وإن الـ Generative Language API مفعّل."));
    }

    private static string ExtractAnswer(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
            {
                var parts = candidates[0].GetProperty("content").GetProperty("parts");
                var sb = new StringBuilder();
                foreach (var part in parts.EnumerateArray())
                    if (part.TryGetProperty("text", out var value)) sb.AppendLine(value.GetString());
                var answer = sb.ToString().Trim();
                if (answer.Length > 0) return answer;
            }
            if (document.RootElement.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out var reason))
                return T("The model declined this question (" + reason.GetString() + "). Try asking it differently.", "الموديل رفض يجاوب على السؤال ده (" + reason.GetString() + "). جرّب تصيغ السؤال بشكل تاني.");
        }
        catch { }
        return T("Google replied but the answer could not be read. Try again.", "وصل رد من جوجل بس مش قادر أقرأه. جرّب تاني.");
    }

    private static string Explain(HttpStatusCode status, string body)
    {
        var detail = body.Length > 400 ? body[..400] : body;
        return status switch
        {
            HttpStatusCode.BadRequest when detail.Contains("API_KEY_INVALID", StringComparison.OrdinalIgnoreCase) || detail.Contains("API key not valid", StringComparison.OrdinalIgnoreCase)
                => T("The key is not valid. Remove it and paste a new one from Google AI Studio.", "المفتاح مش صحيح. امسحه من الإعدادات وحط مفتاح جديد من Google AI Studio."),
            HttpStatusCode.BadRequest => T("Google rejected the request. Try rephrasing the question. (" + detail + ")", "الطلب مرفوض من جوجل. جرّب تصيغ السؤال بشكل تاني. (" + detail + ")"),
            HttpStatusCode.Forbidden => T("The key is not enabled or needs verification. Open Google AI Studio and check that it works.", "المفتاح مش مفعّل أو محتاج تحقق. افتح Google AI Studio واتأكد إن المفتاح شغال."),
            HttpStatusCode.TooManyRequests => T("You hit the rate limit for this key. Wait a minute and try again, or use another key.", "عدّيت الحد المسموح على المفتاح ده. استنى دقيقة وجرّب، أو استخدم مفتاح تاني."),
            HttpStatusCode.Unauthorized => T("Google rejected the key. Remove it and paste a new one.", "جوجل رفضت المفتاح. امسحه وحط واحد جديد."),
            HttpStatusCode.ServiceUnavailable => T("Google is busy right now. Try again in a moment.", "خدمة جوجل مشغولة دلوقتي. جرّب بعد شوية."),
            _ => $"Google returned an error ({(int)status}). Try again, and if it keeps happening remove the key and paste a new one."
        };
    }
}
