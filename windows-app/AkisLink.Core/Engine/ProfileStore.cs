using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AkisLink.Core.Models;
using AkisLink.Core.Native;

namespace AkisLink.Core.Engine;

public sealed class SavedProfile
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("savedUtc")]
    public DateTime SavedUtc { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("settings")]
    public AppSettings Settings { get; set; } = new();
}

public sealed class SettingsExportBundle
{
    [JsonPropertyName("format")]
    public string Format { get; set; } = "fcarriers-settings-v1";

    [JsonPropertyName("exportedUtc")]
    public DateTime ExportedUtc { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("settings")]
    public AppSettings Settings { get; set; } = new();

    [JsonPropertyName("profiles")]
    public List<SavedProfile> Profiles { get; set; } = [];
}

/// <summary>
/// Manages named AkisLink configuration profiles and safe JSON export/import.
/// </summary>
public static class ProfileStore
{
    public const int MaxProfiles = 20;

    public static List<SavedProfile> LoadAll(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            string raw = File.ReadAllText(path, Encoding.UTF8);
            var list = JsonSerializer.Deserialize<List<SavedProfile>>(raw, SettingsStore.JsonOptions) ?? [];
            foreach (var p in list)
            {
                p.Name = SanitizeName(p.Name);
                p.Settings ??= SettingsStore.CreateDefaults();
                SettingsStore.Normalize(p.Settings);
            }
            return list.Where(p => !string.IsNullOrEmpty(p.Name)).Take(MaxProfiles).ToList();
        }
        catch
        {
            return [];
        }
    }

    public static string SanitizeName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string trimmed = raw.Trim();
        var sb = new StringBuilder(Math.Min(trimmed.Length, 40));
        foreach (char c in trimmed)
        {
            if (c >= 32 && c != 127 && sb.Length < 40) sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    public static List<SavedProfile> SaveProfile(string path, string name, AppSettings settings)
    {
        string clean = SanitizeName(name);
        if (string.IsNullOrEmpty(clean)) throw new ArgumentException("Profile name is required.", nameof(name));
        var list = LoadAll(path);
        var cloned = settings.Clone();
        cloned.ActiveProfileName = clean;
        SettingsStore.Normalize(cloned);

        int existingIdx = list.FindIndex(p => p.Name.Equals(clean, StringComparison.OrdinalIgnoreCase));
        var entry = new SavedProfile { Name = clean, SavedUtc = DateTime.UtcNow, Settings = cloned };
        if (existingIdx >= 0) list[existingIdx] = entry;
        else
        {
            list.Insert(0, entry);
            if (list.Count > MaxProfiles) list.RemoveRange(MaxProfiles, list.Count - MaxProfiles);
        }

        string json = JsonSerializer.Serialize(list, SettingsStore.JsonOptions);
        ProcessNative.SaveTextAtomic(path, json);
        return list;
    }

    public static List<SavedProfile> DeleteProfile(string path, string name)
    {
        var list = LoadAll(path);
        list.RemoveAll(p => p.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        string json = JsonSerializer.Serialize(list, SettingsStore.JsonOptions);
        ProcessNative.SaveTextAtomic(path, json);
        return list;
    }

    public static void ClearAll(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public static void ExportToFile(string filePath, AppSettings current, IReadOnlyList<SavedProfile> profiles)
    {
        var bundle = new SettingsExportBundle
        {
            ExportedUtc = DateTime.UtcNow,
            Settings = current.Clone(),
            Profiles = profiles.Select(p => new SavedProfile
            {
                Name = SanitizeName(p.Name),
                SavedUtc = p.SavedUtc,
                Settings = p.Settings.Clone()
            }).ToList()
        };
        SettingsStore.Normalize(bundle.Settings);
        foreach (var p in bundle.Profiles) SettingsStore.Normalize(p.Settings);
        string json = JsonSerializer.Serialize(bundle, SettingsStore.JsonOptions);
        ProcessNative.SaveTextAtomic(filePath, json);
    }

    public static SettingsExportBundle ImportFromFile(string filePath)
    {
        string raw = File.ReadAllText(filePath, Encoding.UTF8);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        if (root.TryGetProperty("settings", out _))
        {
            var bundle = JsonSerializer.Deserialize<SettingsExportBundle>(raw, SettingsStore.JsonOptions)
                         ?? throw new InvalidDataException("Invalid FCarriers export bundle.");
            bundle.Settings ??= SettingsStore.CreateDefaults();
            SettingsStore.Normalize(bundle.Settings);
            bundle.Profiles ??= [];
            foreach (var p in bundle.Profiles)
            {
                p.Name = SanitizeName(p.Name);
                p.Settings ??= SettingsStore.CreateDefaults();
                SettingsStore.Normalize(p.Settings);
            }
            bundle.Profiles = bundle.Profiles.Where(p => !string.IsNullOrEmpty(p.Name)).Take(MaxProfiles).ToList();
            return bundle;
        }
        // Fallback: accept a plain user-settings.json directly!
        var single = JsonSerializer.Deserialize<AppSettings>(raw, SettingsStore.JsonOptions)
                     ?? throw new InvalidDataException("Invalid settings JSON.");
        SettingsStore.Normalize(single);
        return new SettingsExportBundle { Settings = single, Profiles = [] };
    }
}
