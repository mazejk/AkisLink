using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using AkisLink.Core.Models;

namespace AkisLink.Core.Engine;

public sealed record GeneratedSingBoxConfig(string Json, int ApiPort, string ApiSecret, string EffectiveServer, string EffectiveInterface);

public static class SingBoxConfigBuilder
{
    public const string DiscordPresetApps = "Discord.exe, DiscordPTB.exe, DiscordCanary.exe, Update.exe";
    public const string BrowserPresetApps = "chrome.exe, msedge.exe, firefox.exe, brave.exe, opera.exe, opera_gx.exe, vivaldi.exe";

    public static readonly string[] AdTelemetryDomainSuffixes =
    [
        // Google / YouTube / AdMob / DoubleClick ads & analytics
        "doubleclick.net", "googlesyndication.com", "googleadservices.com",
        "adservice.google.com", "google-analytics.com", "googletagmanager.com",
        "googletagservices.com", "app-measurement.com", "admob.com",
        "imasdk.googleapis.com",
        // Meta / TikTok / ByteDance / Social ads & trackers
        "ads.facebook.com", "an.facebook.com", "pixel.facebook.com",
        "analytics.facebook.com", "ads.tiktok.com", "ads-sg.tiktok.com",
        "analytics.tiktok.com", "log.tiktokv.com", "mon.tiktokv.com",
        "pangle-global.com", "pangolin-sdk-toutiao.com",
        "ads.linkedin.com", "ads.twitter.com", "ads-api.twitter.com",
        "ads.pinterest.com", "ads.reddit.com", "events.redditmedia.com",
        "ads.snapchat.com", "tr.snapchat.com",
        // Amazon / Yahoo / Apple / Yandex ads
        "amazon-adsystem.com", "advertising.com", "ads.yahoo.com",
        "gemini.yahoo.com", "iadsdk.apple.com", "metrics.icloud.com",
        "yandexadexchange.net", "an.yandex.ru", "mc.yandex.ru",
        // Programmatic ad exchanges, popups, native ads & mobile ad SDKs
        "taboola.com", "outbrain.com", "criteo.com", "criteo.net",
        "pubmatic.com", "rubiconproject.com", "openx.net", "adnxs.com",
        "adsrvr.org", "casalemedia.com", "indexww.com", "lijit.com",
        "smartadserver.com", "yieldmo.com", "sharethrough.com",
        "triplelift.com", "33across.com", "quantserve.com",
        "scorecardresearch.com", "moatads.com", "doubleverify.com",
        "adsafeprotected.com", "zemanta.com", "mgid.com", "revcontent.com",
        "popads.net", "popcash.net", "propellerads.com", "exoclick.com",
        "juicyads.com", "trafficjunky.net", "hilltopads.net", "adsterra.com",
        "adcolony.com", "applovin.com", "applvn.com", "unityads.unity3d.com",
        "ironsrc.com", "supersonicads.com", "vungle.com", "chartboost.com",
        "inmobi.com", "mopub.com", "startappservice.com", "tapjoy.com",
        "flurry.com", "appsflyer.com", "adjust.com", "kochava.com",
        "braze.com", "onesignal.com", "hotjar.com", "fullstory.com",
        "mixpanel.com", "amplitude.com", "segment.io",
        // Windows / GPU / Adobe telemetry & ads
        "telemetry.microsoft.com", "vortex.data.microsoft.com",
        "settings-win.data.microsoft.com", "watson.telemetry.microsoft.com",
        "oca.telemetry.microsoft.com", "sqm.telemetry.microsoft.com",
        "telecommand.telemetry.microsoft.com", "ads.msn.com",
        "telemetry.nvidia.com", "events.gfe.nvidia.com", "gfwsl.geforce.com",
        "adobedtm.com", "omtrdc.net", "demdex.net"
    ];

    public static readonly string[] DataSaverProcesses =
    [
        "UsoClient.exe", "MoUsoCoreWorker.exe", "TiWorker.exe",
        "TrustedInstaller.exe", "wuauclt.exe", "OneDrive.exe",
        "OneDriveStandaloneUpdater.exe", "MicrosoftEdgeUpdate.exe", "GoogleUpdate.exe"
    ];

    public static (int Port, string Secret) AllocateLoopbackApiCredentials()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        byte[] bytes = RandomNumberGenerator.GetBytes(16);
        string secret = Convert.ToHexString(bytes).ToLowerInvariant();
        return (port, secret);
    }

    public static GeneratedSingBoxConfig Build(
        AppSettings settings,
        string resolvedWifiAdapter,
        int? fixedApiPort = null,
        string? fixedApiSecret = null,
        string? serverOverride = null,
        string tunInterfaceName = "FCarriersHotspot",
        string? directInterface = null)
    {
        bool isUsbAdb = string.Equals(settings.ConnectionMode, "usb", StringComparison.OrdinalIgnoreCase);
        bool isUsbRndis = string.Equals(settings.ConnectionMode, "usb_rndis", StringComparison.OrdinalIgnoreCase);
        string effectiveServer = isUsbAdb
            ? "127.0.0.1"
            : (!string.IsNullOrWhiteSpace(serverOverride) ? serverOverride.Trim() : settings.PhoneAddress.Trim());
        if (!SettingsStore.IsValidIPv4(effectiveServer))
            throw new ArgumentException("PhoneAddress must be a valid IPv4 address.");
        if (settings.Port < 1 || settings.Port > 65535)
            throw new ArgumentException("Port must be 1 to 65535.");
        if (settings.Mtu < 1280 || settings.Mtu > 1500)
            throw new ArgumentException("MTU must be 1280 to 1500.");

        string effectiveInterface = isUsbAdb
            ? "USB"
            : (string.IsNullOrWhiteSpace(resolvedWifiAdapter) ? (isUsbRndis ? "Ethernet" : "Wi-Fi") : resolvedWifiAdapter);
        string[] appList = SettingsStore.ParseAndValidateBypassApps(settings.BypassApps);
        bool wantInclude = string.Equals(settings.SplitTunnelMode, "include", StringComparison.OrdinalIgnoreCase);
        if (wantInclude && appList.Length == 0)
        {
            throw new ArgumentException("SplitWire include mode requires at least one app in the app list.");
        }
        bool includeOnly = wantInclude && appList.Length > 0;
        var (apiPort, apiSecret) = fixedApiPort.HasValue && !string.IsNullOrEmpty(fixedApiSecret)
            ? (fixedApiPort.Value, fixedApiSecret)
            : AllocateLoopbackApiCredentials();

        string effectiveDnsPreset = settings.BlockAds && settings.DnsPreset != "custom" ? "adguard" : settings.DnsPreset;
        var dnsServers = BuildDnsServers(effectiveDnsPreset, settings.CustomDohUrl);

        var excludeAddresses = new List<string> { $"{effectiveServer}/32" };
        if (settings.BypassLan)
        {
            excludeAddresses.Add("10.0.0.0/8");
            excludeAddresses.Add("172.16.0.0/12");
            excludeAddresses.Add("192.168.0.0/16");
            excludeAddresses.Add("169.254.0.0/16");
            if (settings.EnableIPv6)
            {
                excludeAddresses.Add("fe80::/10");
                excludeAddresses.Add("fc00::/7");
            }
        }

        var phoneOutbound = new Dictionary<string, object>
        {
            ["type"] = "socks",
            ["tag"] = "phone",
            ["server"] = effectiveServer,
            ["server_port"] = settings.Port,
            ["version"] = "5"
        };
        if (isUsbAdb)
        {
            phoneOutbound["udp_over_tcp"] = new Dictionary<string, object>
            {
                ["enabled"] = true,
                ["version"] = 2
            };
        }
        else
        {
            phoneOutbound["bind_interface"] = effectiveInterface;
        }

        var outbounds = new List<object> { phoneOutbound };
        if (appList.Length > 0)
        {
            var directOutbound = new Dictionary<string, object> { ["type"] = "direct", ["tag"] = "direct" };
            if (!string.IsNullOrWhiteSpace(directInterface) &&
                !string.Equals(directInterface, effectiveInterface, StringComparison.OrdinalIgnoreCase))
            {
                directOutbound["bind_interface"] = directInterface.Trim();
            }
            outbounds.Add(directOutbound);
        }

        var rules = new List<object>
        {
            new Dictionary<string, object> { ["action"] = "sniff" }
        };

        if (includeOnly)
        {
            // Scope DNS hijack, QUIC blocking, and Ad blocking strictly to included SplitWire apps
            // so non-included apps keep local/campus DNS and normal Wi-Fi/Ethernet behavior untouched.
            rules.Add(new Dictionary<string, object>
            {
                ["process_name"] = appList,
                ["protocol"] = "dns",
                ["action"] = "hijack-dns"
            });
            if (settings.BlockQuic)
            {
                rules.Add(new Dictionary<string, object>
                {
                    ["process_name"] = appList,
                    ["protocol"] = "quic",
                    ["action"] = "reject"
                });
            }
            if (settings.BlockAds)
            {
                rules.Add(new Dictionary<string, object>
                {
                    ["process_name"] = appList,
                    ["domain_suffix"] = AdTelemetryDomainSuffixes,
                    ["action"] = "reject"
                });
            }
            rules.Add(new Dictionary<string, object>
            {
                ["process_name"] = appList,
                ["outbound"] = "phone"
            });
        }
        else
        {
            // In Exclude mode, route explicitly excluded apps to direct FIRST so DataSaver/BlockQuic/BlockAds never block them.
            if (appList.Length > 0)
            {
                rules.Add(new Dictionary<string, object>
                {
                    ["process_name"] = appList,
                    ["outbound"] = "direct"
                });
            }
            rules.Add(new Dictionary<string, object> { ["protocol"] = "dns", ["action"] = "hijack-dns" });
            if (settings.BlockQuic)
            {
                rules.Add(new Dictionary<string, object> { ["protocol"] = "quic", ["action"] = "reject" });
            }
            if (settings.BlockAds)
            {
                rules.Add(new Dictionary<string, object>
                {
                    ["domain_suffix"] = AdTelemetryDomainSuffixes,
                    ["action"] = "reject"
                });
            }
            if (settings.DataSaver)
            {
                rules.Add(new Dictionary<string, object>
                {
                    ["process_name"] = DataSaverProcesses,
                    ["action"] = "reject"
                });
            }
        }

        string stack = settings.TunStack is "gvisor" or "system" ? settings.TunStack : "mixed";
        string safeTunName = string.IsNullOrWhiteSpace(tunInterfaceName) ? "FCarriersHotspot" : tunInterfaceName.Trim();

        // Use RFC 2544 benchmark space (198.18.0.1/30) so TUN never collides with 172.16.0.0/12 (Docker/WSL2/LAN),
        // and only bind an IPv6 TUN address when IPv6 routing is explicitly enabled.
        string[] tunAddresses = settings.EnableIPv6
            ? ["198.18.0.1/30", "fdfe:dcba:9876::1/126"]
            : ["198.18.0.1/30"];

        var config = new Dictionary<string, object>
        {
            ["log"] = new Dictionary<string, object> { ["level"] = "warn", ["timestamp"] = true },
            ["dns"] = new Dictionary<string, object>
            {
                ["servers"] = dnsServers,
                ["final"] = "mobile-dns",
                ["strategy"] = settings.EnableIPv6 ? "prefer_ipv4" : "ipv4_only"
            },
            ["inbounds"] = new object[]
            {
                new Dictionary<string, object>
                {
                    ["type"] = "tun",
                    ["tag"] = "pc",
                    ["interface_name"] = safeTunName,
                    ["address"] = tunAddresses,
                    ["mtu"] = settings.Mtu,
                    ["auto_route"] = true,
                    ["strict_route"] = true,
                    ["stack"] = stack,
                    ["endpoint_independent_nat"] = true,
                    ["udp_timeout"] = "3m",
                    ["route_exclude_address"] = excludeAddresses
                }
            },
            ["outbounds"] = outbounds,
            ["route"] = new Dictionary<string, object>
            {
                ["rules"] = rules,
                ["final"] = includeOnly ? "direct" : "phone",
                ["auto_detect_interface"] = true,
                ["default_domain_resolver"] = "mobile-dns"
            },
            ["experimental"] = new Dictionary<string, object>
            {
                ["clash_api"] = new Dictionary<string, object>
                {
                    ["external_controller"] = $"127.0.0.1:{apiPort}",
                    ["secret"] = apiSecret
                }
            }
        };

        string json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
        return new GeneratedSingBoxConfig(json, apiPort, apiSecret, effectiveServer, effectiveInterface);
    }

    public static List<Dictionary<string, object>> BuildDnsServers(string preset, string customUrl)
    {
        switch (preset)
        {
            case "google":
                return [MakeDoh("8.8.8.8", 443, "/dns-query", "dns.google")];
            case "quad9":
                return [MakeDoh("9.9.9.9", 443, "/dns-query", "dns.quad9.net")];
            case "adguard":
                return [MakeDoh("94.140.14.14", 443, "/dns-query", "dns.adguard-dns.com")];
            case "udp":
                return
                [
                    new Dictionary<string, object>
                    {
                        ["type"] = "udp",
                        ["tag"] = "mobile-dns",
                        ["server"] = "1.1.1.1",
                        ["server_port"] = 53,
                        ["detour"] = "phone"
                    }
                ];
            case "custom":
                if (!Uri.TryCreate(customUrl?.Trim(), UriKind.Absolute, out var uri)
                    || !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(uri.DnsSafeHost))
                {
                    throw new ArgumentException("Custom DoH URL must be a valid https:// address.");
                }
                string safeHost = uri.DnsSafeHost;
                string path = string.IsNullOrWhiteSpace(uri.AbsolutePath) || uri.AbsolutePath == "/" ? "/dns-query" : uri.AbsolutePath;
                int port = uri.IsDefaultPort ? 443 : uri.Port;
                bool isIp = IPAddress.TryParse(safeHost, out _);
                var primary = MakeDoh(safeHost, port, path, isIp ? null : safeHost);
                if (isIp) return [primary];

                primary["domain_resolver"] = "bootstrap-dns";
                var bootstrap = new Dictionary<string, object>
                {
                    ["type"] = "udp",
                    ["tag"] = "bootstrap-dns",
                    ["server"] = "1.1.1.1",
                    ["server_port"] = 53,
                    ["detour"] = "phone"
                };
                return [primary, bootstrap];
            default:
                return [MakeDoh("1.1.1.1", 443, "/dns-query", "cloudflare-dns.com")];
        }
    }

    private static Dictionary<string, object> MakeDoh(string server, int port, string path, string? sni)
    {
        var tls = new Dictionary<string, object> { ["enabled"] = true };
        if (!string.IsNullOrEmpty(sni)) tls["server_name"] = sni;
        return new Dictionary<string, object>
        {
            ["type"] = "https",
            ["tag"] = "mobile-dns",
            ["server"] = server,
            ["server_port"] = port,
            ["path"] = path,
            ["tls"] = tls,
            ["detour"] = "phone"
        };
    }
}
