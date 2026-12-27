using System.Text.Json;

namespace GameLagDoctor.Core;

/// <summary>
/// The only place UI text comes from. Two JSON files ship as embedded resources,
/// one per language, and every string in the app is looked up by key.
/// </summary>
public sealed class LocalizationService
{
    private static readonly Lazy<LocalizationService> Instance = new(() => new LocalizationService());
    public static LocalizationService Current => Instance.Value;

    private readonly Dictionary<string, string> english;
    private readonly Dictionary<string, string> arabic;

    public bool IsEnglish { get; private set; } = true;
    public event Action? LanguageChanged;

    private LocalizationService()
    {
        english = Load("Strings_en.json");
        arabic = Load("Strings_ar.json");
    }

    private static Dictionary<string, string> Load(string fileName)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var stream = typeof(LocalizationService).Assembly.GetManifestResourceStream("GameLagDoctor.Resources." + fileName);
            if (stream is null) return map;
            using var reader = new StreamReader(stream);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
            if (parsed is null) return map;
            foreach (var item in parsed) map[item.Key] = item.Value;
        }
        catch { /* an unreadable resource falls back to the key name, never to a crash */ }
        return map;
    }

    /// <summary>Restores the saved language. Called once at startup, before any window is built.</summary>
    public void LoadSaved(bool isEnglish)
    {
        IsEnglish = isEnglish;
    }

    public void SetLanguage(bool isEnglish)
    {
        if (IsEnglish == isEnglish) return;
        IsEnglish = isEnglish;
        LanguageChanged?.Invoke();
    }

    public string T(string key)
    {
        var map = IsEnglish ? english : arabic;
        if (map.TryGetValue(key, out var value)) return value;
        if (english.TryGetValue(key, out var fallback)) return fallback;
        return key;
    }

    public string Format(string key, params object?[] args)
    {
        var template = T(key);
        try { return string.Format(template, args); }
        catch (FormatException) { return template; }
    }

    /// <summary>True when both language files define the key; used by the startup self-check.</summary>
    public bool Has(string key) => english.ContainsKey(key) && arabic.ContainsKey(key);

    public IReadOnlyCollection<string> MissingInEitherLanguage()
    {
        var missing = new List<string>();
        foreach (var key in english.Keys) if (!arabic.ContainsKey(key)) missing.Add(key);
        foreach (var key in arabic.Keys) if (!english.ContainsKey(key)) missing.Add(key);
        return missing;
    }
}

/// <summary>Short access point for the localization service.</summary>
public static class Loc
{
    public static bool IsEnglish => LocalizationService.Current.IsEnglish;
    public static string T(string key) => LocalizationService.Current.T(key);
    public static string Format(string key, params object?[] args) => LocalizationService.Current.Format(key, args);
}
