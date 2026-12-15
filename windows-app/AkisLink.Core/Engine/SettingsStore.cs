using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AkisLink.Core.Models;
using AkisLink.Core.Native;

namespace AkisLink.Core.Engine;

public static class SettingsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex SafeProcessRegex = new(@"^[\p{L}\p{N}._+()& -]{1,80}$", RegexOptions.Compiled);
    private static readonly Regex HasExtRegex = new(@"\.[A-Za-z0-9]{1,8}$", RegexOptions.Compiled);
    private static readonly Regex BadPathCharsRegex = new(@"[\\/:*?""<>|]", RegexOptions.Compiled);

    public static readonly string[] ValidDnsPresets = ["cloudflare", "google", "quad9", "adguard", "udp", "custom"];

    public static string GetRuntimeDirectory(bool smokeTest = false)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string baseDir = Path.Combine(localAppData, "FCarriers", smokeTest ? "SmokeRuntime" : "Runtime");
        Directory.CreateDirectory(baseDir);
        if (!smokeTest)
        {
            // One-time seamless migration from AkisLink -> FCarriers so existing settings/profiles/history carry over.
            string legacyDir = Path.Combine(localAppData, "AkisLink", "Runtime");
            if (Directory.Exists(legacyDir))
            {
                foreach (string file in new[] { "user-settings.json", "profiles.json", "session-history.json" })
                {
                    try
                    {
                        string src = Path.Combine(legacyDir, file);
                        string dst = Path.Combine(baseDir, file);
                        if (File.Exists(src) && !File.Exists(dst)) File.Copy(src, dst);
                    }
                    catch { }
                }
            }
        }
        return baseDir;
    }

    public static string GetSettingsPath(bool smokeTest = false) =>
        Path.Combine(GetRuntimeDirectory(smokeTest), smokeTest ? "smoke-settings.json" : "user-settings.json");

    public static AppSettings CreateDefaults() => new()
    {
        Language = "en"
    };

    public static (AppSettings Settings, bool LoadWarning) Load(string path)
    {
        var defaults = CreateDefaults();
        if (!File.Exists(path)) return (defaults, false);
        try
        {
            string raw = File.ReadAllText(path, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<AppSettings>(raw, JsonOptions) ?? defaults;
            Normalize(loaded);
            return (loaded, false);
        }
        catch
        {
            return (defaults, true);
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        Normalize(settings);
        string json = JsonSerializer.Serialize(settings, JsonOptions);
        ProcessNative.SaveTextAtomic(path, json);
    }

    public static void Normalize(AppSettings s)
    {
        if (s.Language is not ("en" or "tr")) s.Language = "en";
        if (s.ConnectionMode is not ("wifi" or "usb" or "usb_rndis")) s.ConnectionMode = "wifi";
        if (s.RoutingMode is not ("tun" or "proxy")) s.RoutingMode = "tun";
        if (s.TunStack is not ("mixed" or "gvisor" or "system")) s.TunStack = "mixed";
        if (s.SplitTunnelMode is not ("exclude" or "include")) s.SplitTunnelMode = "exclude";
        if (s.Theme is not ("system" or "light" or "dark")) s.Theme = "system";
        if (!ValidDnsPresets.Contains(s.DnsPreset)) s.DnsPreset = "cloudflare";
        if (s.Mtu < 1280 || s.Mtu > 1500) s.Mtu = 1400;
        if (s.Port < 1 || s.Port > 65535) s.Port = 1080;
        if (s.SessionDataLimitGb < 0 || s.SessionDataLimitGb > 1000) s.SessionDataLimitGb = 0;
        if (string.IsNullOrWhiteSpace(s.InterfaceAlias)) s.InterfaceAlias = "Auto";
        s.Ssid ??= "DIRECT-FC-FCarriers";
        s.PhoneAddress ??= "192.168.49.1";
        s.CustomDohUrl ??= "";
        s.BypassApps ??= "";
        s.AdbPath ??= "";
        s.ActiveProfileName ??= "";
    }

    public static void ResetAppearanceDefaults(AppSettings s)
    {
        s.Theme = "system";
        s.MinimizeToTray = true;
        s.StartWithWindows = false;
        s.AutoConnect = false;
    }

    public static void ResetNetworkDefaults(AppSettings s)
    {
        s.PhoneAddress = "192.168.49.1";
        s.Port = 1080;
        s.InterfaceAlias = "Auto";
        s.DnsPreset = "cloudflare";
        s.CustomDohUrl = "";
        s.Mtu = 1400;
        s.TunStack = "mixed";
        s.DataSaver = false;
        s.BlockAds = false;
        s.BypassLan = true;
        s.BlockQuic = false;
        s.SplitTunnelMode = "exclude";
        s.BypassApps = "";
        s.AdbPath = "";
        s.EnableIPv6 = false;
    }

    public static void ResetRoutingDefaults(AppSettings s)
    {
        s.RoutingMode = "tun";
    }

    public static bool IsValidSsid(string? ssid)
    {
        if (string.IsNullOrWhiteSpace(ssid)) return false;
        string trimmed = ssid.Trim();
        if (Encoding.UTF8.GetByteCount(trimmed) > 32) return false;
        return !trimmed.Any(ch => ch < 32);
    }

    public static bool IsValidIPv4(string? ip) =>
        IPAddress.TryParse(ip?.Trim(), out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork;

    public static bool IsValidCustomDohUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(uri.Host);

    public static string[] ParseAndValidateBypassApps(string? raw)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in raw.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string item = part.Trim();
            if (string.IsNullOrWhiteSpace(item)) continue;
            if (BadPathCharsRegex.IsMatch(item) || item.StartsWith("..", StringComparison.Ordinal) || !SafeProcessRegex.IsMatch(item))
            {
                throw new ArgumentException($"Invalid process name: {item}", nameof(raw));
            }
            if (!HasExtRegex.IsMatch(item)) item += ".exe";
            if (seen.Add(item)) result.Add(item);
        }
        return result.ToArray();
    }

    public static string FormatBytes(long bytes)
    {
        long safe = Math.Max(0, bytes);
        if (safe < 1024) return $"{safe} B";
        if (safe < 1024 * 1024) return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", safe / 1024.0);
        if (safe < 1024L * 1024L * 1024L) return string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", safe / (1024.0 * 1024.0));
        return string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB", safe / (1024.0 * 1024.0 * 1024.0));
    }
}
