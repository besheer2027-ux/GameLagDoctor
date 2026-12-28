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

    /// <summary>
    /// How many strings each language actually loaded. Two empty dictionaries compare equal, so a
    /// check that only compared them would pass on a build that shipped no text at all.
    /// </summary>
    public int EnglishCount => english.Count;
    public int ArabicCount => arabic.Count;

    /// <summary>Keys whose text is empty in either language. The self-test fails on any.</summary>
    public IReadOnlyList<string> EmptyValues()
    {
        var empty = new List<string>();
        foreach (var pair in english) if (string.IsNullOrWhiteSpace(pair.Value)) empty.Add("en:" + pair.Key);
        foreach (var pair in arabic) if (string.IsNullOrWhiteSpace(pair.Value)) empty.Add("ar:" + pair.Key);
        return empty;
    }

    /// <summary>
    /// Keys whose two translations do not take the same number of placeholders, which would print a
    /// literal {0} in one language only.
    /// </summary>
    public IReadOnlyList<string> PlaceholderMismatches()
    {
        static int Count(string text)
        {
            var total = 0;
            for (var index = 0; index < text.Length - 1; index++)
                if (text[index] == '{' && char.IsDigit(text[index + 1])) total++;
            return total;
        }

        var mismatched = new List<string>();
        foreach (var pair in english)
        {
            if (!arabic.TryGetValue(pair.Key, out var translated)) continue;
            if (Count(pair.Value) != Count(translated)) mismatched.Add(pair.Key);
        }
        return mismatched;
    }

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
