using GameLagDoctor.Core.Journal;
using Microsoft.Win32;

namespace GameLagDoctor.Infrastructure;

public sealed record RegistryValueSnapshot(bool Existed, JournalValueKind Kind, string? Value);

/// <summary>
/// Registry access behind one interface. Reads never throw: a missing key or a
/// denied hive returns null so callers keep the "read what Windows allows" behaviour.
/// </summary>
public interface IRegistryStore
{
    string? ReadString(RegistryHive hive, string path, string name);
    string? ReadString(RegistryHive hive, RegistryView view, string path, string name);
    int? ReadDword(RegistryHive hive, string path, string name);
    RegistryValueSnapshot Read(RegistryHive hive, string path, string name);
    bool WriteString(RegistryHive hive, string path, string name, string value);
    bool WriteDword(RegistryHive hive, string path, string name, int value);
    bool Write(RegistryHive hive, string path, string name, JournalValueKind kind, string? value);
    bool DeleteValue(RegistryHive hive, string path, string name);
    bool KeyExists(RegistryHive hive, string path);
    IReadOnlyList<string> SubKeyNames(RegistryHive hive, string path);
    IReadOnlyList<string> ValueNames(RegistryHive hive, string path);

    /// <summary>Removes a key and everything under it, for the app's own throwaway keys.</summary>
    bool DeleteKey(RegistryHive hive, string path);
}

public sealed class RegistryStore : IRegistryStore
{
    private static RegistryKey? Open(RegistryHive hive, RegistryView view, string path, bool writable)
    {
        try { return RegistryKey.OpenBaseKey(hive, view).OpenSubKey(path, writable); }
        catch { return null; }
    }

    public string? ReadString(RegistryHive hive, string path, string name) =>
        ReadString(hive, RegistryView.Default, path, name);

    public string? ReadString(RegistryHive hive, RegistryView view, string path, string name)
    {
        using var key = Open(hive, view, path, false);
        try { return key?.GetValue(name)?.ToString(); } catch { return null; }
    }

    public int? ReadDword(RegistryHive hive, string path, string name)
    {
        using var key = Open(hive, RegistryView.Default, path, false);
        try { return key?.GetValue(name) is int value ? value : null; } catch { return null; }
    }

    public RegistryValueSnapshot Read(RegistryHive hive, string path, string name)
    {
        using var key = Open(hive, RegistryView.Default, path, false);
        try
        {
            if (key is null || !key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase))
                return new RegistryValueSnapshot(false, JournalValueKind.Other, null);
            var raw = key.GetValue(name);
            return raw switch
            {
                int number => new RegistryValueSnapshot(true, JournalValueKind.DWord, number.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                long number => new RegistryValueSnapshot(true, JournalValueKind.QWord, number.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                string text => new RegistryValueSnapshot(true, key.GetValueKind(name) == RegistryValueKind.ExpandString ? JournalValueKind.ExpandString : JournalValueKind.String, text),
                _ => new RegistryValueSnapshot(true, JournalValueKind.Other, raw?.ToString())
            };
        }
        catch { return new RegistryValueSnapshot(false, JournalValueKind.Other, null); }
    }

    public bool WriteString(RegistryHive hive, string path, string name, string value) =>
        Write(hive, path, name, JournalValueKind.String, value);

    public bool WriteDword(RegistryHive hive, string path, string name, int value) =>
        Write(hive, path, name, JournalValueKind.DWord, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public bool Write(RegistryHive hive, string path, string name, JournalValueKind kind, string? value)
    {
        try
        {
            using var key = RegistryKey.OpenBaseKey(hive, RegistryView.Default).CreateSubKey(path, true);
            if (key is null) return false;
            switch (kind)
            {
                case JournalValueKind.DWord:
                    key.SetValue(name, int.Parse(value ?? "0", System.Globalization.CultureInfo.InvariantCulture), RegistryValueKind.DWord);
                    break;
                case JournalValueKind.QWord:
                    key.SetValue(name, long.Parse(value ?? "0", System.Globalization.CultureInfo.InvariantCulture), RegistryValueKind.QWord);
                    break;
                case JournalValueKind.ExpandString:
                    key.SetValue(name, value ?? string.Empty, RegistryValueKind.ExpandString);
                    break;
                case JournalValueKind.String:
                    key.SetValue(name, value ?? string.Empty, RegistryValueKind.String);
                    break;
                default:
                    return false;
            }
            return true;
        }
        catch { return false; }
    }

    public bool DeleteValue(RegistryHive hive, string path, string name)
    {
        using var key = Open(hive, RegistryView.Default, path, true);
        try
        {
            if (key is null) return false;
            key.DeleteValue(name, false);
            return true;
        }
        catch { return false; }
    }

    public bool KeyExists(RegistryHive hive, string path)
    {
        using var key = Open(hive, RegistryView.Default, path, false);
        return key is not null;
    }

    public IReadOnlyList<string> SubKeyNames(RegistryHive hive, string path)
    {
        using var key = Open(hive, RegistryView.Default, path, false);
        try { return key?.GetSubKeyNames() ?? Array.Empty<string>(); } catch { return Array.Empty<string>(); }
    }

    public IReadOnlyList<string> ValueNames(RegistryHive hive, string path)
    {
        using var key = Open(hive, RegistryView.Default, path, false);
        try { return key?.GetValueNames() ?? Array.Empty<string>(); } catch { return Array.Empty<string>(); }
    }

    public bool DeleteKey(RegistryHive hive, string path)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            baseKey.DeleteSubKeyTree(path, false);
            return true;
        }
        catch { return false; }
    }
}
