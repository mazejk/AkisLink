using System.Net.Http;
using System.Text.Json;

namespace AkisLink.Core.Engine;

public sealed record UpdateCheckResult(
    bool Success,
    bool UpdateAvailable,
    string LatestVersion,
    string ReleaseUrl,
    string InstallerDownloadUrl = "",
    string ErrorMessage = "");

public static class UpdateChecker
{
    // Query the releases list (instead of /releases/latest) so pre-releases like v2.0.0-preview.x are also detected.
    private const string DefaultReleasesApi = "https://api.github.com/repos/mazejk/FCarriers/releases?per_page=10";
    private const string LegacyReleasesApi = "https://api.github.com/repos/mazejk/AkisLink/releases?per_page=10";
    private static readonly string[] TrustedDownloadPrefixes =
    [
        "https://github.com/mazejk/FCarriers/releases/download/",
        "https://github.com/mazejk/AkisLink/releases/download/"
    ];

    private static bool IsTrustedDownloadUrl(string url) =>
        TrustedDownloadPrefixes.Any(prefix => url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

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
        if (root.ValueKind == JsonValueKind.Array)
        {
            return ParseReleaseList(currentVersion, root);
        }
        return ParseSingleRelease(currentVersion, root);
    }

    private static UpdateCheckResult ParseReleaseList(string currentVersion, JsonElement array)
    {
        bool currentIsPre = ParseSemVer(currentVersion).IsPrerelease;
        UpdateCheckResult? bestStable = null;
        UpdateCheckResult? bestAny = null;

        foreach (var item in array.EnumerateArray())
        {
            if (item.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) continue;
            bool isPre = item.TryGetProperty("prerelease", out var pr) && pr.ValueKind == JsonValueKind.True;
            var parsed = ParseSingleRelease(currentVersion, item);
            if (!parsed.Success) continue;

            if (bestAny == null || CompareVersions(bestAny.LatestVersion, parsed.LatestVersion) < 0)
            {
                bestAny = parsed;
            }
            if (!isPre && (bestStable == null || CompareVersions(bestStable.LatestVersion, parsed.LatestVersion) < 0))
            {
                bestStable = parsed;
            }
        }

        // Stable users only see stable updates unless no stable release exists yet; preview users see newest of all.
        var chosen = currentIsPre ? bestAny : (bestStable ?? bestAny);
        return chosen ?? new UpdateCheckResult(false, false, "", "", "", "NO_RELEASES");
    }

    private static UpdateCheckResult ParseSingleRelease(string currentVersion, JsonElement root)
    {
        string tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "") : "";
        string htmlUrl = root.TryGetProperty("html_url", out var u) ? (u.GetString() ?? "") : "";
        if (string.IsNullOrWhiteSpace(tag))
        {
            return new UpdateCheckResult(false, false, "", "", "", "NO_TAG");
        }
        if (!Uri.TryCreate(htmlUrl, UriKind.Absolute, out var parsed)
            || !parsed.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            htmlUrl = "https://github.com/mazejk/FCarriers/releases";
        }

        string installerUrl = "";
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "";
                string dl = asset.TryGetProperty("browser_download_url", out var b) ? (b.GetString() ?? "") : "";
                if (name.EndsWith("-setup-x64.exe", StringComparison.OrdinalIgnoreCase)
                    && IsTrustedDownloadUrl(dl))
                {
                    installerUrl = dl;
                    break;
                }
            }
        }

        string cleanLatest = tag.Trim().TrimStart('v', 'V');
        bool newer = CompareVersions(currentVersion, cleanLatest) < 0;
        return new UpdateCheckResult(true, newer, cleanLatest, htmlUrl, installerUrl);
    }

    public static async Task<UpdateCheckResult> CheckLatestAsync(
        string currentVersion,
        string apiUrl = DefaultReleasesApi,
        CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", $"FCarriers/{currentVersion}");
            req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            if ((int)resp.StatusCode == 404 && string.Equals(apiUrl, DefaultReleasesApi, StringComparison.Ordinal))
            {
                using var fallbackReq = new HttpRequestMessage(HttpMethod.Get, LegacyReleasesApi);
                fallbackReq.Headers.TryAddWithoutValidation("User-Agent", $"FCarriers/{currentVersion}");
                fallbackReq.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                using var fallbackResp = await http.SendAsync(fallbackReq, ct).ConfigureAwait(false);
                if (!fallbackResp.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult(false, false, "", "", "", $"HTTP {(int)fallbackResp.StatusCode}");
                }
                string fallbackJson = await fallbackResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return ParseReleaseJson(currentVersion, fallbackJson);
            }
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, false, "", "", "", $"HTTP {(int)resp.StatusCode}");
            }
            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseReleaseJson(currentVersion, json);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, "", "", "", ex.GetType().Name);
        }
    }

    public static async Task<string> DownloadInstallerAsync(
        string downloadUrl,
        string version,
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        if (!IsTrustedDownloadUrl(downloadUrl))
        {
            throw new InvalidOperationException("Untrusted update download URL.");
        }
        string safeVer = new string(version.Where(c => char.IsLetterOrDigit(c) || c is '.' or '-').ToArray());
        string targetPath = Path.Combine(Path.GetTempPath(), $"FCarriers-{safeVer}-setup-x64.exe");
        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.part";

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            using var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", $"FCarriers/{version}");
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            long? total = resp.Content.Headers.ContentLength;
            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                byte[] buf = new byte[65536];
                long readTotal = 0;
                int lastPct = -1;
                while (true)
                {
                    using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    idleCts.CancelAfter(TimeSpan.FromSeconds(30));
                    int n = await src.ReadAsync(buf, idleCts.Token).ConfigureAwait(false);
                    if (n <= 0) break;
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    readTotal += n;
                    if (total is > 0)
                    {
                        int pct = (int)Math.Min(100, (readTotal * 100L) / total.Value);
                        if (pct != lastPct)
                        {
                            lastPct = pct;
                            progress?.Report(pct);
                        }
                    }
                }
                if (readTotal <= 0 || (total is > 0 && readTotal != total.Value))
                {
                    throw new IOException($"Incomplete installer download ({readTotal} of {total?.ToString() ?? "unknown"} bytes).");
                }
            }

            File.Move(tempPath, targetPath, overwrite: true);
            return targetPath;
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }
}
