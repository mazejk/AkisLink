using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AkisLink.Core.Native;

namespace AkisLink.Core.Engine;

public sealed class SessionHistoryEntry
{
    [JsonPropertyName("startedUtc")]
    public DateTime StartedUtc { get; set; }

    [JsonPropertyName("endedUtc")]
    public DateTime EndedUtc { get; set; }

    [JsonPropertyName("durationSeconds")]
    public long DurationSeconds { get; set; }

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "Wi-Fi TUN";

    [JsonPropertyName("totalBytes")]
    public long TotalBytes { get; set; }
}

public sealed record SessionRollup(int SessionCount, long TotalBytes, TimeSpan TotalDuration);

/// <summary>
/// Privacy-safe local session summary store (durations and byte totals only — zero URLs, SSIDs, or IPs).
/// </summary>
public static class SessionHistoryStore
{
    public const int MaxEntries = 25;

    public static List<SessionHistoryEntry> Load(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            string raw = File.ReadAllText(path, Encoding.UTF8);
            var list = JsonSerializer.Deserialize<List<SessionHistoryEntry>>(raw, SettingsStore.JsonOptions);
            return list ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static void Record(string path, SessionHistoryEntry entry)
    {
        if (entry.DurationSeconds < 1 && entry.TotalBytes <= 0) return;
        var list = Load(path);
        list.Insert(0, entry);
        if (list.Count > MaxEntries)
        {
            list.RemoveRange(MaxEntries, list.Count - MaxEntries);
        }
        string json = JsonSerializer.Serialize(list, SettingsStore.JsonOptions);
        ProcessNative.SaveTextAtomic(path, json);
    }

    public static void Clear(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    public static SessionRollup SummarizeLastDays(IReadOnlyList<SessionHistoryEntry> entries, int days, DateTime? nowUtc = null)
    {
        DateTime cutoff = (nowUtc ?? DateTime.UtcNow).AddDays(-days);
        int count = 0;
        long bytes = 0;
        long seconds = 0;
        foreach (var e in entries)
        {
            if (e.EndedUtc >= cutoff)
            {
                count++;
                bytes += Math.Max(0, e.TotalBytes);
                seconds += Math.Max(0, e.DurationSeconds);
            }
        }
        return new SessionRollup(count, bytes, TimeSpan.FromSeconds(seconds));
    }
}
