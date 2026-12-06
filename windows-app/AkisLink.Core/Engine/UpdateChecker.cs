using System.Net.Http;
using System.Text.Json;

namespace AkisLink.Core.Engine;

public sealed record UpdateCheckResult(
    bool Success,
    bool UpdateAvailable,
    string LatestVersion,
    string ReleaseUrl,
    string ErrorMessage = "");

public static class UpdateChecker
{
    private const string DefaultReleasesApi = "https://api.github.com/repos/mazejk/AkisLink/releases/latest";

    public static int CompareVersions(string? currentRaw, string? latestRaw)
    {
        var cur = ParseSemVer(currentRaw);
        var lat = ParseSemVer(latestRaw);
        if (cur.Major != lat.Major) return cur.Major.CompareTo(lat.Major);
        if (cur.Minor != lat.Minor) return cur.Minor.CompareTo(lat.Minor);
        if (cur.Patch != lat.Patch) return cur.Patch.CompareTo(lat.Patch);
        if (cur.IsPrerelease != lat.IsPrerelease) return cur.IsPrerelease ? -1 : 1;
        return ComparePreRelease(cur.PreLabel, lat.PreLabel);
    }

    private static int ComparePreRelease(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return 0;
        string[] pa = a.Split('.');
        string[] pb = b.Split('.');
        int count = Math.Min(pa.Length, pb.Length);
        for (int i = 0; i < count; i++)
        {
            bool aNum = int.TryParse(pa[i], out int av);
            bool bNum = int.TryParse(pb[i], out int bv);
            int cmp = (aNum && bNum)
                ? av.CompareTo(bv)
                : string.Compare(pa[i], pb[i], StringComparison.OrdinalIgnoreCase);
            if (cmp != 0) return cmp;
        }
        return pa.Length.CompareTo(pb.Length);
    }

    private static (int Major, int Minor, int Patch, bool IsPrerelease, string PreLabel) ParseSemVer(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (0, 0, 0, false, "");
        string clean = raw.Trim();
        if (clean.StartsWith('v') || clean.StartsWith('V')) clean = clean[1..];
        int dash = clean.IndexOf('-');
        string core = dash >= 0 ? clean[..dash] : clean;
        string pre = dash >= 0 ? clean[(dash + 1)..] : "";
        string[] parts = core.Split('.');
        int major = parts.Length > 0 && int.TryParse(parts[0], out int m) ? m : 0;
        int minor = parts.Length > 1 && int.TryParse(parts[1], out int n) ? n : 0;
        int patch = parts.Length > 2 && int.TryParse(parts[2], out int p) ? p : 0;
        return (major, minor, patch, !string.IsNullOrEmpty(pre), pre);
    }

    public static UpdateCheckResult ParseReleaseJson(string currentVersion, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "") : "";
        string htmlUrl = root.TryGetProperty("html_url", out var u) ? (u.GetString() ?? "") : "";
        if (string.IsNullOrWhiteSpace(tag))
        {
            return new UpdateCheckResult(false, false, "", "", "NO_TAG");
        }
        if (!Uri.TryCreate(htmlUrl, UriKind.Absolute, out var parsed)
            || !parsed.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            htmlUrl = "https://github.com/mazejk/AkisLink/releases";
        }
        string cleanLatest = tag.Trim().TrimStart('v', 'V');
        bool newer = CompareVersions(currentVersion, cleanLatest) < 0;
        return new UpdateCheckResult(true, newer, cleanLatest, htmlUrl);
    }

    public static async Task<UpdateCheckResult> CheckLatestAsync(
        string currentVersion,
        string apiUrl = DefaultReleasesApi,
        CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", $"AkisLink/{currentVersion}");
            req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            using var resp = await http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, false, "", "", $"HTTP {(int)resp.StatusCode}");
            }
            string json = await resp.Content.ReadAsStringAsync(ct);
            return ParseReleaseJson(currentVersion, json);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, "", "", ex.GetType().Name);
        }
    }
}
