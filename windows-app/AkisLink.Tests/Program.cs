using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AkisLink.Core.Engine;
using AkisLink.Core.Localization;
using AkisLink.Core.Models;
using AkisLink.Core.Native;
using AkisLink.Service;

namespace AkisLink.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static string? _singBoxPath;

    private static async Task<int> Main(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--check-singbox", StringComparison.OrdinalIgnoreCase))
                _singBoxPath = args[i + 1];
        }
        Run("SettingsStore validation and normalization", TestSettingsStore);
        Run("ProfileStore named profiles & JSON export/import round-trip", TestProfileStore);
        Run("SingBoxConfigBuilder Wi-Fi + DataSaver + BypassApps + Custom Hostname DoH", TestSingBoxWifiConfig);
        Run("SingBoxConfigBuilder USB udp_over_tcp v2 + Custom IP DoH + IPv6 + QUIC", TestSingBoxUsbConfig);
        Run("SingBoxConfigBuilder SplitWire include-only mode + BlockAds + gVisor + NAT tuning", TestSingBoxSplitWireAndPerf);
        Run("SingBoxConfigBuilder USB Direct (No ADB / RNDIS) + UsbNetworkNative matcher", TestUsbRndisMode);
        Run("WlanNative WPA2 profile XML builder & escaping", TestWlanProfileXml);
        await RunAsync("NetworkDoctor RFC 5389 STUN UDP codec & live loopback probe", TestStunDoctorAsync);
        Run("Localization covers all error codes in EN and TR", TestLocalization);
        Run("UpdateChecker semantic version comparison & release JSON parsing", TestUpdateChecker);
        Run("SessionHistoryStore record, cap, 7-day rollup, and clear", TestSessionHistoryStore);
        await RunAsync("WindowsProxyManager override builder and live PAC probe", TestWindowsProxyManagerAsync);
        await RunAsync("TelemetryClient loopback HTTP + Bearer auth", TestTelemetryLoopbackAsync);
        await RunAsync("Named Pipe RPC round-trip (PipeServer <-> PipeClient)", TestNamedPipeRpcAsync);
        await RunAsync("Named Pipe read timeout & oversized frame guard", TestPipeTimeoutsAndLimitsAsync);
        await RunAsync("ProcessNative graceful sing-box CTRL_BREAK shutdown (zero orphan)", TestGracefulSingBoxShutdownAsync);

        Console.WriteLine($"RESULT: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static async Task RunAsync(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void VerifyWithSingBox(string json, string label)
    {
        if (string.IsNullOrWhiteSpace(_singBoxPath) || !File.Exists(_singBoxPath)) return;
        string tmp = Path.Combine(Path.GetTempPath(), $"akislink-sb-{label}-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            var psi = new ProcessStartInfo(_singBoxPath, $"check -c \"{tmp}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start sing-box");
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            string combined = (stdout + "\n" + stderr).Trim();
            Assert(p.ExitCode == 0, $"sing-box check ({label}) failed ({p.ExitCode}): {combined}");
            Assert(!combined.Contains("deprecated", StringComparison.OrdinalIgnoreCase), $"sing-box check ({label}) emitted deprecation warning: {combined}");
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    private static void TestSettingsStore()
    {
        Assert(SettingsStore.IsValidSsid("DIRECT-AL-AkisLink"), "Valid SSID rejected");
        Assert(!SettingsStore.IsValidSsid(""), "Empty SSID accepted");
        Assert(!SettingsStore.IsValidSsid("a\nb"), "Control char SSID accepted");
        Assert(SettingsStore.IsValidIPv4("192.168.49.1"), "Valid IPv4 rejected");
        Assert(!SettingsStore.IsValidIPv4("2001:db8::1"), "IPv6 accepted as IPv4");
        Assert(!SettingsStore.IsValidIPv4("invalid"), "Invalid IPv4 accepted");
        Assert(SettingsStore.IsValidCustomDohUrl("https://dns.google/dns-query"), "Valid DoH rejected");
        Assert(!SettingsStore.IsValidCustomDohUrl("http://dns.google/dns-query"), "HTTP DoH accepted");

        string[] apps = SettingsStore.ParseAndValidateBypassApps("steam, OneDrive.exe; STEAM.exe");
        Assert(apps.Length == 2 && apps[0] == "steam.exe" && apps[1] == "OneDrive.exe", $"Unexpected parsed apps: {string.Join(",", apps)}");
        string[] specialApps = SettingsStore.ParseAndValidateBypassApps("notepad++.exe, App (x64).exe, A&B.exe");
        Assert(specialApps.Length == 3 && specialApps[0] == "notepad++.exe" && specialApps[1] == "App (x64).exe" && specialApps[2] == "A&B.exe",
            $"Valid Windows process chars rejected: {string.Join(",", specialApps)}");

        bool threw = false;
        try { SettingsStore.ParseAndValidateBypassApps(@"..\evil.exe"); } catch (ArgumentException) { threw = true; }
        Assert(threw, "Path traversal app was not rejected");

        var routingResetTest = new AppSettings { RoutingMode = "proxy", SessionDataLimitGb = 5, AutoDisconnectOnLimit = true };
        SettingsStore.ResetRoutingDefaults(routingResetTest);
        Assert(routingResetTest.RoutingMode == "tun" && routingResetTest.SessionDataLimitGb == 5 && routingResetTest.AutoDisconnectOnLimit,
            "ResetRoutingDefaults should not wipe data limit settings");

        Assert(SettingsStore.FormatBytes(0) == "0 B", "FormatBytes 0 failed");
        Assert(SettingsStore.FormatBytes(1048576).Contains("1") && SettingsStore.FormatBytes(1048576).EndsWith("MB"), "FormatBytes MB failed");

        var defaults = SettingsStore.CreateDefaults();
        Assert(defaults.Language == "en", "Language must default to en");
        Assert(!defaults.DataSaver, "DataSaver must default to false");
        Assert(defaults.SimpleMode, "SimpleMode should default to true");

        string tmpPath = Path.Combine(Path.GetTempPath(), $"akislink-test-{Guid.NewGuid():N}.json");
        try
        {
            var s = new AppSettings { Language = "tr", ConnectionMode = "usb", Mtu = 1360, DataSaver = true, BypassApps = "steam.exe" };
            SettingsStore.Save(tmpPath, s);
            var (reloaded, warn) = SettingsStore.Load(tmpPath);
            Assert(!warn, "Unexpected load warning");
            Assert(reloaded.Language == "tr" && reloaded.ConnectionMode == "usb" && reloaded.Mtu == 1360 && reloaded.BypassApps == "steam.exe", "Reload mismatch");

            SettingsStore.ResetNetworkDefaults(reloaded);
            Assert(!reloaded.DataSaver && reloaded.Mtu == 1400 && reloaded.DnsPreset == "cloudflare", "ResetNetworkDefaults failed");
        }
        finally
        {
            if (File.Exists(tmpPath)) File.Delete(tmpPath);
        }
    }

    private static void TestProfileStore()
    {
        string profPath = Path.Combine(Path.GetTempPath(), $"akislink-prof-{Guid.NewGuid():N}.json");
        string expPath = Path.Combine(Path.GetTempPath(), $"akislink-exp-{Guid.NewGuid():N}.json");
        try
        {
            var s1 = new AppSettings { ConnectionMode = "usb_rndis", Mtu = 1380, BlockAds = true, SimpleMode = false };
            var list = ProfileStore.SaveProfile(profPath, "Gaming USB", s1);
            Assert(list.Count == 1 && list[0].Name == "Gaming USB", "Profile save failed");

            var s2 = new AppSettings { ConnectionMode = "wifi", SplitTunnelMode = "include", BypassApps = "Discord.exe" };
            list = ProfileStore.SaveProfile(profPath, "Dorm SplitWire", s2);
            Assert(list.Count == 2, "Second profile save failed");

            ProfileStore.ExportToFile(expPath, s1, list);
            var imported = ProfileStore.ImportFromFile(expPath);
            Assert(imported.Settings.ConnectionMode == "usb_rndis" && imported.Settings.Mtu == 1380 && imported.Profiles.Count == 2,
                "Export/import bundle round-trip failed");

            list = ProfileStore.DeleteProfile(profPath, "Gaming USB");
            Assert(list.Count == 1 && list[0].Name == "Dorm SplitWire", "Profile delete failed");
            ProfileStore.ClearAll(profPath);
            Assert(ProfileStore.LoadAll(profPath).Count == 0, "ClearAll failed");
        }
        finally
        {
            if (File.Exists(profPath)) File.Delete(profPath);
            if (File.Exists(expPath)) File.Delete(expPath);
        }
    }

    private static void TestSingBoxWifiConfig()
    {
        var settings = new AppSettings
        {
            ConnectionMode = "wifi",
            PhoneAddress = "192.168.49.1",
            Port = 1080,
            DnsPreset = "custom",
            CustomDohUrl = "https://dns.google/dns-query",
            Mtu = 1400,
            BypassLan = true,
            DataSaver = true,
            BypassApps = "steam, OneDrive.exe"
        };

        var built = SingBoxConfigBuilder.Build(settings, "Wi-Fi 2", fixedApiPort: 19999, fixedApiSecret: "deadbeef");
        VerifyWithSingBox(built.Json, "wifi-custom-doh");
        using var doc = JsonDocument.Parse(built.Json);
        var root = doc.RootElement;

        var dnsServers = root.GetProperty("dns").GetProperty("servers");
        Assert(dnsServers.GetArrayLength() == 2, "Hostname custom DoH should include bootstrap-dns");
        Assert(dnsServers[0].GetProperty("domain_resolver").GetString() == "bootstrap-dns", "Missing domain_resolver");
        Assert(dnsServers[0].GetProperty("tls").GetProperty("server_name").GetString() == "dns.google", "Missing SNI");

        var tun = root.GetProperty("inbounds")[0];
        var tunAddrs = tun.GetProperty("address");
        Assert(tunAddrs.GetArrayLength() == 1 && tunAddrs[0].GetString() == "198.18.0.1/30",
            "IPv4-only TUN should use 198.18.0.1/30 and omit IPv6 address");
        var excludedCidrs = tun.GetProperty("route_exclude_address").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert(excludedCidrs.Contains("172.16.0.0/12"), "BypassLan must exclude full 172.16.0.0/12 (Docker/WSL2)");

        var outbounds = root.GetProperty("outbounds");
        Assert(outbounds.GetArrayLength() == 2, "BypassApps should add direct outbound");
        Assert(outbounds[0].GetProperty("bind_interface").GetString() == "Wi-Fi 2", "Wi-Fi outbound should bind resolved adapter");
        Assert(!outbounds[0].TryGetProperty("udp_over_tcp", out _), "Wi-Fi outbound should not enable udp_over_tcp");

        var rules = root.GetProperty("route").GetProperty("rules");
        Assert(rules.GetArrayLength() == 4, $"Expected 4 route rules (sniff, bypassApps, dns, dataSaver), got {rules.GetArrayLength()}");
        Assert(rules[1].GetProperty("outbound").GetString() == "direct", "Excluded apps must route direct BEFORE dns/DataSaver/BlockAds rules");

        var clashApi = root.GetProperty("experimental").GetProperty("clash_api");
        Assert(clashApi.GetProperty("external_controller").GetString() == "127.0.0.1:19999", "Unexpected clash_api controller");
        Assert(clashApi.GetProperty("secret").GetString() == "deadbeef", "Unexpected clash_api secret");
    }

    private static void TestSingBoxUsbConfig()
    {
        var settings = new AppSettings
        {
            ConnectionMode = "usb",
            PhoneAddress = "192.168.49.1",
            Port = 1080,
            DnsPreset = "custom",
            CustomDohUrl = "https://1.1.1.1/dns-query",
            Mtu = 1280,
            BypassLan = true,
            BlockQuic = true,
            DataSaver = false,
            EnableIPv6 = true
        };

        var built = SingBoxConfigBuilder.Build(settings, "Wi-Fi", fixedApiPort: 18888, fixedApiSecret: "abc123");
        VerifyWithSingBox(built.Json, "usb-adb-uot");
        using var doc = JsonDocument.Parse(built.Json);
        var root = doc.RootElement;

        Assert(root.GetProperty("dns").GetProperty("strategy").GetString() == "prefer_ipv4", "IPv6 strategy mismatch");
        var dnsServers = root.GetProperty("dns").GetProperty("servers");
        Assert(dnsServers.GetArrayLength() == 1, "IP custom DoH should not need bootstrap DNS");
        Assert(!dnsServers[0].GetProperty("tls").TryGetProperty("server_name", out _), "IP literal DoH should omit TLS SNI (RFC 6066)");

        var tun = root.GetProperty("inbounds")[0];
        var tunAddrs = tun.GetProperty("address");
        Assert(tunAddrs.GetArrayLength() == 2 && tunAddrs[1].GetString() == "fdfe:dcba:9876::1/126", "IPv6 TUN address missing when EnableIPv6=true");
        var excludedCidrs = tun.GetProperty("route_exclude_address").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert(excludedCidrs.Contains("fe80::/10") && excludedCidrs.Contains("fc00::/7"), "IPv6 BypassLan CIDRs missing");

        var phoneOut = root.GetProperty("outbounds")[0];
        Assert(phoneOut.GetProperty("server").GetString() == "127.0.0.1", "USB mode must target 127.0.0.1");
        Assert(!phoneOut.TryGetProperty("bind_interface", out _), "USB mode must not bind Wi-Fi interface");
        var uot = phoneOut.GetProperty("udp_over_tcp");
        Assert(uot.GetProperty("enabled").GetBoolean() && uot.GetProperty("version").GetInt32() == 2, "USB mode must enable udp_over_tcp v2");

        var rules = root.GetProperty("route").GetProperty("rules");
        Assert(rules.GetArrayLength() == 3, "Expected sniff + dns + quic reject rules");
        Assert(rules[2].GetProperty("protocol").GetString() == "quic", "Expected QUIC reject rule");
    }

    private static void TestSingBoxSplitWireAndPerf()
    {
        var settings = new AppSettings
        {
            ConnectionMode = "wifi",
            PhoneAddress = "192.168.49.1",
            Port = 1080,
            DnsPreset = "cloudflare",
            TunStack = "gvisor",
            BlockAds = true,
            DataSaver = true,
            SplitTunnelMode = "include",
            BypassApps = SingBoxConfigBuilder.DiscordPresetApps
        };

        // Empty BypassApps in include-only mode must fail loudly instead of silently leaking all traffic direct.
        bool emptyIncludeThrew = false;
        try
        {
            SingBoxConfigBuilder.Build(new AppSettings { SplitTunnelMode = "include", BypassApps = "" }, "Wi-Fi");
        }
        catch (ArgumentException)
        {
            emptyIncludeThrew = true;
        }
        Assert(emptyIncludeThrew, "Empty BypassApps in include-only split tunnel must throw");

        var built = SingBoxConfigBuilder.Build(settings, "Wi-Fi", fixedApiPort: 17777, fixedApiSecret: "sec123", directInterface: "Ethernet");
        VerifyWithSingBox(built.Json, "splitwire-include-blockads");
        using var doc = JsonDocument.Parse(built.Json);
        var root = doc.RootElement;

        // Perf & NAT tuning assertions (no deprecated independent_cache in sing-box 1.14+)
        var dns = root.GetProperty("dns");
        Assert(!dns.TryGetProperty("independent_cache", out _), "independent_cache is deprecated in sing-box 1.14+ and must be omitted");
        Assert(SingBoxConfigBuilder.AdTelemetryDomainSuffixes.Length >= 80, "AdTelemetryDomainSuffixes should include comprehensive curated ad/tracker list");
        Assert(SingBoxConfigBuilder.AdTelemetryDomainSuffixes.Contains("doubleclick.net") && SingBoxConfigBuilder.AdTelemetryDomainSuffixes.Contains("taboola.com"),
            "AdTelemetryDomainSuffixes missing major ad networks");
        Assert(dns.GetProperty("servers")[0].GetProperty("server").GetString() == "94.140.14.14", "BlockAds should auto-select AdGuard DNS");

        // Dual-network direct outbound should bind non-phone PC interface when provided.
        var directOut = root.GetProperty("outbounds")[1];
        Assert(directOut.GetProperty("tag").GetString() == "direct" && directOut.GetProperty("bind_interface").GetString() == "Ethernet",
            "SplitWire direct outbound should bind non-phone PC interface");

        // Verify ProcessNative.IsProcessAlive works via PROCESS_QUERY_LIMITED_INFORMATION
        Assert(ProcessNative.IsProcessAlive(Environment.ProcessId), "Current process should report alive");
        Assert(!ProcessNative.IsProcessAlive(9999999), "Invalid PID should report not alive");

        var tun = root.GetProperty("inbounds")[0];
        Assert(tun.GetProperty("stack").GetString() == "gvisor", "TunStack gvisor mismatch");
        Assert(tun.GetProperty("endpoint_independent_nat").GetBoolean(), "endpoint_independent_nat must be true for gaming/voice");
        Assert(tun.GetProperty("udp_timeout").GetString() == "3m", "udp_timeout mismatch");

        // SplitWire include-only assertions: default route = direct, hijack-dns & BlockAds scoped to process_name!
        var route = root.GetProperty("route");
        Assert(route.GetProperty("final").GetString() == "direct", "Include-only mode must route default traffic direct");
        var rules = route.GetProperty("rules");
        // sniff, scoped hijack-dns, scoped blockAds, discord->phone
        Assert(rules.GetArrayLength() == 4, $"Expected 4 rules in include-only+blockAds mode, got {rules.GetArrayLength()}");
        Assert(rules[1].TryGetProperty("process_name", out _), "Include-only hijack-dns must be scoped to included apps");
        Assert(rules[2].TryGetProperty("domain_suffix", out _) && rules[2].TryGetProperty("process_name", out _),
            "Include-only BlockAds rule must be scoped to included apps");
        Assert(rules[3].GetProperty("outbound").GetString() == "phone", "Included apps must route to phone outbound");

        // Verify IPv6 literal custom DoH strips brackets via DnsSafeHost and passes sing-box check.
        var ipv6DohBuilt = SingBoxConfigBuilder.Build(new AppSettings
        {
            ConnectionMode = "usb",
            DnsPreset = "custom",
            CustomDohUrl = "https://[2606:4700:4700::1111]/dns-query",
            EnableIPv6 = true
        }, "Wi-Fi", fixedApiPort: 17778, fixedApiSecret: "sec456");
        VerifyWithSingBox(ipv6DohBuilt.Json, "ipv6-custom-doh");
        using var ipv6Doc = JsonDocument.Parse(ipv6DohBuilt.Json);
        Assert(ipv6Doc.RootElement.GetProperty("dns").GetProperty("servers")[0].GetProperty("server").GetString() == "2606:4700:4700::1111",
            "IPv6 literal custom DoH server must omit square brackets");
    }

    private static void TestUsbRndisMode()
    {
        Assert(UsbNetworkNative.IsLikelyUsbTetherDescription("Remote NDIS based Internet Sharing Device", "Ethernet 3"), "Should match Remote NDIS");
        Assert(UsbNetworkNative.IsLikelyUsbTetherDescription("USB Ethernet/RNDIS Gadget", "Ethernet 4"), "Should match RNDIS Gadget");
        Assert(UsbNetworkNative.IsLikelyUsbTetherDescription("Android USB NCM Network Adapter", "Ethernet 5"), "Should match Android NCM");
        Assert(!UsbNetworkNative.IsLikelyUsbTetherDescription("Intel(R) Wi-Fi 6E AX211 160MHz", "Wi-Fi"), "Should exclude Wi-Fi");
        Assert(!UsbNetworkNative.IsLikelyUsbTetherDescription("Wintun Userspace Tunnel", "FCarriersHotspot"), "Should exclude FCarriers TUN");
        Assert(!UsbNetworkNative.IsLikelyUsbTetherDescription("Wintun Userspace Tunnel", "AkisLinkHotspot"), "Should exclude legacy AkisLink TUN");
        Assert(!UsbNetworkNative.IsLikelyUsbTetherDescription("Hyper-V Virtual Ethernet Adapter", "vEthernet"), "Should exclude Hyper-V");
        Assert(UsbNetworkNative.IsUsableIpv4(IPAddress.Parse("192.168.42.129")), "Normal RFC1918 IP should be usable");
        Assert(!UsbNetworkNative.IsUsableIpv4(IPAddress.Parse("169.254.10.20")), "APIPA 169.254.x.x must be rejected");
        Assert(!UsbNetworkNative.IsUsableIpv4(IPAddress.Any), "0.0.0.0 must be rejected");
        Assert(!UsbNetworkNative.IsUsableIpv4(IPAddress.Loopback), "127.0.0.1 must be rejected");
        _ = UsbNetworkNative.FindCandidateUsbRndisAdapters();

        var settings = new AppSettings
        {
            ConnectionMode = "usb_rndis",
            Port = 1080,
            Mtu = 1380,
            BypassLan = true
        };
        var built = SingBoxConfigBuilder.Build(settings, "Ethernet 3", fixedApiPort: 16666, fixedApiSecret: "rndissec", serverOverride: "192.168.42.129");
        VerifyWithSingBox(built.Json, "usb-rndis");
        using var doc = JsonDocument.Parse(built.Json);
        var root = doc.RootElement;
        var phoneOut = root.GetProperty("outbounds")[0];
        Assert(phoneOut.GetProperty("server").GetString() == "192.168.42.129", "USB RNDIS must target auto-detected phone gateway");
        Assert(phoneOut.GetProperty("bind_interface").GetString() == "Ethernet 3", "USB RNDIS must bind the USB Ethernet adapter");
        Assert(!phoneOut.TryGetProperty("udp_over_tcp", out _), "USB RNDIS uses native UDP, not udp_over_tcp");
    }

    private static void TestWlanProfileXml()
    {
        string xml = WlanNative.BuildWpa2ProfileXml("DIRECT-AL-My&Net", "pass<word>&123");
        Assert(xml.Contains("DIRECT-AL-My&amp;Net"), "SSID XML escaping missing");
        Assert(xml.Contains("pass&lt;word&gt;&amp;123"), "Passphrase XML escaping missing");
        Assert(xml.Contains("<authentication>WPA2PSK</authentication>"), "WPA2PSK auth missing");
        Assert(xml.Contains("<connectionMode>manual</connectionMode>"), "Manual connectionMode missing");

        string autoXml = WlanNative.BuildWpa2ProfileXml("DIRECT-AL-AutoNet", "Secret1234", autoConnect: true);
        Assert(autoXml.Contains("<connectionMode>auto</connectionMode>"), "Auto connectionMode missing when autoConnect=true");

        // Profile name matching (exact + Windows auto-numbered duplicate profile + strict rejection).
        Assert(WlanNative.MatchSavedProfileName("DIRECT-AL-AkisLink", ["Home", "DIRECT-AL-AkisLink 2", "DIRECT-AL-AkisLink"]) == "DIRECT-AL-AkisLink",
            "Exact profile match should take precedence over suffixed match");
        Assert(WlanNative.MatchSavedProfileName("DIRECT-AL-AkisLink", ["Home", "DIRECT-AL-AkisLink 2"]) == "DIRECT-AL-AkisLink 2",
            "Windows auto-numbered profile match failed");
        Assert(WlanNative.MatchSavedProfileName("DIRECT-AL-AkisLink", ["DIRECT-AL-AkisLink Other", "DIRECT-AL-AkisLink2"]) == null,
            "Unrelated profile name should not match");

        // Deterministic 628-byte WLAN_AVAILABLE_NETWORK struct layout verification.
        IntPtr mem = System.Runtime.InteropServices.Marshal.AllocHGlobal(628);
        try
        {
            byte[] zeros = new byte[628];
            System.Runtime.InteropServices.Marshal.Copy(zeros, 0, mem, 628);
            byte[] profBytes = Encoding.Unicode.GetBytes("DIRECT-AL-AkisLink 2\0");
            System.Runtime.InteropServices.Marshal.Copy(profBytes, 0, mem, profBytes.Length);
            byte[] ssidBytes = Encoding.UTF8.GetBytes("DIRECT-AL-AkisLink");
            System.Runtime.InteropServices.Marshal.WriteInt32(mem, 512, ssidBytes.Length);
            System.Runtime.InteropServices.Marshal.Copy(ssidBytes, 0, IntPtr.Add(mem, 516), ssidBytes.Length);
            System.Runtime.InteropServices.Marshal.WriteInt32(mem, 552, 1); // uNumberOfBssids = 1
            System.Runtime.InteropServices.Marshal.WriteInt32(mem, 604, 88); // wlanSignalQuality = 88
            System.Runtime.InteropServices.Marshal.WriteInt32(mem, 620, 2); // WLAN_AVAILABLE_NETWORK_HAS_PROFILE
            Guid testGuid = Guid.NewGuid();
            var parsed = WlanNative.ParseAvailableNetworkEntry(mem, testGuid, "Wi-Fi");
            Assert(parsed != null && parsed.Ssid == "DIRECT-AL-AkisLink" && parsed.ProfileName == "DIRECT-AL-AkisLink 2"
                   && parsed.HasProfile && !parsed.IsConnected && parsed.SignalQuality == 88 && parsed.InterfaceGuid == testGuid,
                "WLAN_AVAILABLE_NETWORK binary entry decoding mismatch");

            // Non-broadcasting (bssCount=0) and disconnected entry should be ignored.
            System.Runtime.InteropServices.Marshal.WriteInt32(mem, 552, 0);
            Assert(WlanNative.ParseAvailableNetworkEntry(mem, testGuid, "Wi-Fi") == null,
                "Non-broadcasting ghost network should be skipped");
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(mem);
        }

        // Live non-destructive WLAN API checks (safe both with and without Wi-Fi adapter / Location permission).
        var ifaces = WlanNative.GetWifiInterfaces();
        int totalProfiles = 0;
        foreach (var iface in ifaces)
        {
            var profs = WlanNative.GetSavedProfileNames(iface.InterfaceGuid);
            totalProfiles += profs.Length;
            Assert(profs.All(p => !string.IsNullOrWhiteSpace(p) && p.Length <= 255), "Decoded invalid WLAN profile name");
        }
        var available = WlanNative.GetAvailableNetworks();
        foreach (var net in available)
        {
            Assert(net.Ssid.Length is >= 1 and <= 32, $"Decoded out-of-range SSID length: {net.Ssid.Length}");
            Assert(net.SignalQuality <= 100, $"Decoded out-of-range signal quality: {net.SignalQuality}");
        }
        Console.WriteLine($"       (live WLAN: {ifaces.Length} adapter(s), {available.Length} visible network(s), {totalProfiles} saved profile(s))");

        // Non-location IP Helper NIC checks must never throw.
        _ = WlanNative.HasAnyWifiAdapterUpNoLocation();
        Assert(!WlanNative.IsWifiAdapterUpNoLocation(Guid.Empty, "__nonexistent_nic__"), "Nonexistent NIC should not report up");
        Assert(WlanNative.ListWifiAdapterNames().Contains("Auto"), "ListWifiAdapterNames must include Auto");

        const string nonexistent = "__akislink_nonexistent_test_ssid__";
        Assert(!WlanNative.HasSavedProfile(nonexistent), "Nonexistent SSID unexpectedly reported saved profile");
        var (ok, detail) = WlanNative.ConnectToSavedProfile(nonexistent);
        Assert(!ok && (detail == "NO_SAVED_PROFILE" || detail == "NO_WIFI_ADAPTER" || detail.StartsWith("WLAN_OPEN_", StringComparison.Ordinal)),
            $"Unexpected ConnectToSavedProfile result for nonexistent SSID: ok={ok}, detail={detail}");
    }

    private static async Task TestStunDoctorAsync()
    {
        using var mockStun = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)mockStun.Client.LocalEndPoint!).Port;

        var serverTask = Task.Run(async () =>
        {
            var received = await mockStun.ReceiveAsync();
            byte[] req = received.Buffer;
            // Build valid RFC 5389 Binding Success Response with XOR-MAPPED-ADDRESS (198.51.100.42:54321)
            byte[] resp = new byte[32];
            resp[0] = 0x01; resp[1] = 0x01; // Binding Success
            resp[2] = 0x00; resp[3] = 0x0C; // Attr len = 12
            Array.Copy(req, 4, resp, 4, 16); // Magic cookie + Transaction ID
            // Attribute 0x0020 (XOR-MAPPED-ADDRESS), len 8
            resp[20] = 0x00; resp[21] = 0x20;
            resp[22] = 0x00; resp[23] = 0x08;
            resp[24] = 0x00; resp[25] = 0x01; // IPv4
            ushort xPort = (ushort)(54321 ^ 0x2112);
            resp[26] = (byte)(xPort >> 8); resp[27] = (byte)(xPort & 0xFF);
            uint ip = (198u << 24) | (51u << 16) | (100u << 8) | 42u;
            uint xIp = ip ^ 0x2112A442u;
            resp[28] = (byte)(xIp >> 24); resp[29] = (byte)((xIp >> 16) & 0xFF);
            resp[30] = (byte)((xIp >> 8) & 0xFF); resp[31] = (byte)(xIp & 0xFF);
            await mockStun.SendAsync(resp, received.RemoteEndPoint);
        });

        var (ok, latencyMs, detail) = await NetworkDoctor.ProbeStunUdpAsync("127.0.0.1", port, timeoutMs: 2000);
        await serverTask;
        Assert(ok && latencyMs >= 0 && detail.Contains("IPv4"), $"STUN probe failed: ok={ok}, ms={latencyMs}, detail={detail}");
    }

    private static void TestLocalization()
    {
        var codes = new[]
        {
            "CLIENT_ALREADY_RUNNING", "WIFI_TIMEOUT", "ADB_MISSING", "USB_NO_DEVICE", "USB_RNDIS_MISSING",
            "PHONE_UNREACHABLE", "PHONE_NOT_READY", "SSID_INVALID", "ENGINE_MISSING",
            "START_DENIED", "ENGINE_EXIT", "DATA_LIMIT", "HTTP_PROXY_UNREACHABLE", "UNKNOWN"
        };
        foreach (string code in codes)
        {
            string en = Strings.RecoveryMessage("en", code);
            string tr = Strings.RecoveryMessage("tr", code);
            Assert(!string.IsNullOrWhiteSpace(en) && !string.IsNullOrWhiteSpace(tr) && en != tr, $"Bilingual message failed for {code}");
        }
    }

    private static void TestUpdateChecker()
    {
        Assert(UpdateChecker.CompareVersions("2.0.0-preview.2", "2.0.0-preview.3") < 0, "preview.2 should be older than preview.3");
        Assert(UpdateChecker.CompareVersions("2.0.0-preview.2", "2.0.0-preview.10") < 0, "preview.2 should be older than preview.10");
        Assert(UpdateChecker.CompareVersions("2.0.0-preview.3", "2.0.0") < 0, "prerelease should be older than stable");
        Assert(UpdateChecker.CompareVersions("2.0.0-preview.4", "3.0.0") < 0, "2.0.0-preview.4 should upgrade to 3.0.0");
        Assert(UpdateChecker.CompareVersions("3.0.0", "3.0.1") < 0, "3.0.0 should upgrade to 3.0.1");
        Assert(UpdateChecker.CompareVersions("2.0.0", "2.0.0") == 0, "equal versions should return 0");
        Assert(UpdateChecker.CompareVersions("2.1.0", "2.0.9") > 0, "2.1.0 should be newer than 2.0.9");

        var newer = UpdateChecker.ParseReleaseJson("2.0.0-preview.3",
            "{\"tag_name\":\"v2.0.0\",\"html_url\":\"https://github.com/mazejk/AkisLink/releases/tag/v2.0.0\"}");
        Assert(newer.Success && newer.UpdateAvailable && newer.LatestVersion == "2.0.0", "Failed to detect newer stable release");

        var same = UpdateChecker.ParseReleaseJson("2.0.0-preview.3",
            "{\"tag_name\":\"v2.0.0-preview.3\",\"html_url\":\"https://github.com/mazejk/AkisLink/releases/tag/v2.0.0-preview.3\"}");
        Assert(same.Success && !same.UpdateAvailable, "Same version should not flag update");

        var badUrl = UpdateChecker.ParseReleaseJson("1.0.0",
            "{\"tag_name\":\"v2.0.0\",\"html_url\":\"javascript:alert(1)\"}");
        Assert(badUrl.Success && badUrl.ReleaseUrl == "https://github.com/mazejk/FCarriers/releases", "Non-HTTPS release URL was not sanitized");

        string releasesArray = """
            [
              {"tag_name":"v2.0.0-preview.9","draft":true,"prerelease":true,"html_url":"https://github.com/mazejk/AkisLink/releases/tag/v2.0.0-preview.9"},
              {"tag_name":"v2.0.0-preview.4","draft":false,"prerelease":true,"html_url":"https://github.com/mazejk/AkisLink/releases/tag/v2.0.0-preview.4",
               "assets":[{"name":"AkisLink-2.0.0-preview.4-setup-x64.exe","browser_download_url":"https://github.com/mazejk/AkisLink/releases/download/v2.0.0-preview.4/AkisLink-2.0.0-preview.4-setup-x64.exe"}]}
            ]
            """;
        var fromList = UpdateChecker.ParseReleaseJson("2.0.0-preview.3", releasesArray);
        Assert(fromList.Success && fromList.UpdateAvailable && fromList.LatestVersion == "2.0.0-preview.4"
               && fromList.InstallerDownloadUrl.EndsWith("-setup-x64.exe"),
            "Failed to parse pre-release list & trusted setup-x64.exe asset URL");

        string fcarriersRelease = """
            {"tag_name":"v3.2.0","draft":false,"prerelease":false,"html_url":"https://github.com/mazejk/FCarriers/releases/tag/v3.2.0",
             "assets":[{"name":"FCarriers-3.2.0-setup-x64.exe","browser_download_url":"https://github.com/mazejk/FCarriers/releases/download/v3.2.0/FCarriers-3.2.0-setup-x64.exe"}]}
            """;
        var fcParsed = UpdateChecker.ParseReleaseJson("3.1.2", fcarriersRelease);
        Assert(fcParsed.Success && fcParsed.UpdateAvailable && fcParsed.LatestVersion == "3.2.0"
               && fcParsed.InstallerDownloadUrl.EndsWith("FCarriers-3.2.0-setup-x64.exe"),
            "UpdateChecker must accept FCarriers release download URLs");
    }

    private static void TestSessionHistoryStore()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"akislink-hist-{Guid.NewGuid():N}.json");
        try
        {
            DateTime now = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 30; i++)
            {
                SessionHistoryStore.Record(tmp, new SessionHistoryEntry
                {
                    StartedUtc = now.AddDays(-i).AddMinutes(-10),
                    EndedUtc = now.AddDays(-i),
                    DurationSeconds = 600,
                    Mode = i % 2 == 0 ? "Wi-Fi TUN" : "USB Proxy",
                    TotalBytes = 10_000_000
                });
            }
            var loaded = SessionHistoryStore.Load(tmp);
            Assert(loaded.Count == SessionHistoryStore.MaxEntries, $"History should cap at {SessionHistoryStore.MaxEntries}, got {loaded.Count}");

            // Last 7 days: entries with EndedUtc >= now-7d. Since newest 25 entries are days 5..29 -> Wait: loop inserted i=0..29 so newest (at index 0) is i=29!
            // Let's explicitly test SummarizeLastDays with controlled entries:
            var controlled = new List<SessionHistoryEntry>
            {
                new() { StartedUtc = now.AddHours(-2), EndedUtc = now.AddHours(-1), DurationSeconds = 3600, Mode = "Wi-Fi TUN", TotalBytes = 500_000_000 },
                new() { StartedUtc = now.AddDays(-3), EndedUtc = now.AddDays(-3).AddMinutes(30), DurationSeconds = 1800, Mode = "USB TUN", TotalBytes = 250_000_000 },
                new() { StartedUtc = now.AddDays(-14), EndedUtc = now.AddDays(-14).AddMinutes(10), DurationSeconds = 600, Mode = "Wi-Fi Proxy", TotalBytes = 999_000_000 }
            };
            var rollup = SessionHistoryStore.SummarizeLastDays(controlled, 7, now);
            Assert(rollup.SessionCount == 2 && rollup.TotalBytes == 750_000_000 && rollup.TotalDuration == TimeSpan.FromSeconds(5400),
                $"Rollup mismatch: count={rollup.SessionCount}, bytes={rollup.TotalBytes}, dur={rollup.TotalDuration}");

            SessionHistoryStore.Clear(tmp);
            Assert(SessionHistoryStore.Load(tmp).Count == 0, "Clear did not empty history");
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    private static async Task TestWindowsProxyManagerAsync()
    {
        string bypassOverride = WindowsProxyManager.BuildProxyOverride(true);
        Assert(bypassOverride.Contains("192.168.*"), "Bypass LAN override missing 192.168.*");
        Assert(bypassOverride.Contains("127.*"), "Bypass LAN override missing 127.*");
        Assert(bypassOverride.Contains("172.16.*") && bypassOverride.Contains("172.31.*"), "Bypass LAN override missing full 172.16-31.* range");
        Assert(WindowsProxyManager.BuildProxyOverride(false) == "<local>", "Non-LAN override should be <local>");

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            while (await reader.ReadLineAsync() is { } line && line.Length > 0) { }
            const string pac = "function FindProxyForURL(url, host) { return \"PROXY 127.0.0.1:8080; DIRECT\"; }";
            byte[] resp = Encoding.UTF8.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Type: application/x-ns-proxy-autoconfig\r\nContent-Length: {pac.Length}\r\nConnection: close\r\n\r\n{pac}");
            await stream.WriteAsync(resp);
            await stream.FlushAsync();
        });

        bool ok = await WindowsProxyManager.ProbeHttpProxyAsync("127.0.0.1", port);
        await serverTask;
        Assert(ok, "PAC probe failed against valid local mock");
    }

    private static async Task TestTelemetryLoopbackAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        const string secret = "unitsecret99";

        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            bool authOk = false;
            while (await reader.ReadLineAsync() is { } line && line.Length > 0)
            {
                if (line == $"Authorization: Bearer {secret}") authOk = true;
            }
            string body = authOk
                ? "{\"downloadTotal\":42000000,\"uploadTotal\":3500000,\"connections\":[{\"id\":\"a\"},{\"id\":\"b\"}]}"
                : "{}";
            byte[] resp = Encoding.UTF8.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
            await stream.WriteAsync(resp);
            await stream.FlushAsync();
        });

        var snap = await TelemetryClient.FetchAsync(port, secret);
        await serverTask;

        Assert(snap.Available, "Telemetry not available");
        Assert(snap.DownloadTotal == 42000000 && snap.UploadTotal == 3500000 && snap.ActiveConnections == 2,
            $"Telemetry mismatch: dl={snap.DownloadTotal}, ul={snap.UploadTotal}, conns={snap.ActiveConnections}");
    }

    private static async Task TestNamedPipeRpcAsync()
    {
        string testPipe = $@"LOCAL\AkisLinkTestPipe_{Guid.NewGuid():N}";
        string tmpRuntime = Path.Combine(Path.GetTempPath(), $"akislink-rt-{Guid.NewGuid():N}");
        using var controller = new RoutingController(AppContext.BaseDirectory, tmpRuntime);
        using var server = new PipeServer(controller, testPipe);
        server.Start();
        try
        {
            await Task.Delay(150);
            var ping = await PipeClient.SendAsync(new PipeCommand { Action = "ping" }, testPipe, timeoutMs: 2000);
            Assert(ping is { Ok: true, Status.Phase: "STOPPED" }, "Pipe ping failed");

            var bad = await PipeClient.SendAsync(new PipeCommand { Action = "nope" }, testPipe, timeoutMs: 2000);
            Assert(bad is { Ok: false, Error: "UNKNOWN_ACTION" }, "Unknown action should fail cleanly");

            var stop = await PipeClient.SendAsync(new PipeCommand { Action = "stop" }, testPipe, timeoutMs: 2000);
            Assert(stop is { Ok: true, Status.Phase: "STOPPED" }, "Pipe stop failed");
        }
        finally
        {
            await server.StopAsync();
            try { Directory.Delete(tmpRuntime, true); } catch { }
        }
    }

    private static async Task TestPipeTimeoutsAndLimitsAsync()
    {
        // 1. Stalled pipe server: PipeClient must honor timeoutMs across ReadLineAsync too.
        string stalledPipe = $@"LOCAL\AkisLinkStallPipe_{Guid.NewGuid():N}";
        using var stallServer = new System.IO.Pipes.NamedPipeServerStream(
            stalledPipe, System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        using var stallCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var acceptTask = stallServer.WaitForConnectionAsync(stallCts.Token);

        var sw = Stopwatch.StartNew();
        var stalledReply = await PipeClient.SendAsync(new PipeCommand { Action = "ping" }, stalledPipe, timeoutMs: 300);
        sw.Stop();
        Assert(stalledReply == null, "Stalled pipe should return null on timeout");
        Assert(sw.ElapsedMilliseconds < 2000, $"PipeClient read timeout took too long: {sw.ElapsedMilliseconds} ms");
        stallCts.Cancel();
        try { await acceptTask; } catch { }

        // 2. Oversized (>64 KB) line sent to PipeServer: must drop oversized request safely and stay healthy.
        string guardPipe = $@"LOCAL\AkisLinkGuardPipe_{Guid.NewGuid():N}";
        string tmpRuntime = Path.Combine(Path.GetTempPath(), $"akislink-guard-{Guid.NewGuid():N}");
        using var controller = new RoutingController(AppContext.BaseDirectory, tmpRuntime);
        using var server = new PipeServer(controller, guardPipe);
        server.Start();
        try
        {
            await Task.Delay(120);
            using (var rawClient = new System.IO.Pipes.NamedPipeClientStream(".", guardPipe, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous))
            {
                await rawClient.ConnectAsync(2000);
                byte[] hugePayload = Encoding.UTF8.GetBytes(new string('A', 70 * 1024) + "\n");
                try { await rawClient.WriteAsync(hugePayload); await rawClient.FlushAsync(); } catch { }
            }
            var pingAfter = await PipeClient.SendAsync(new PipeCommand { Action = "ping" }, guardPipe, timeoutMs: 2000);
            Assert(pingAfter is { Ok: true, Status.Phase: "STOPPED" }, "PipeServer failed to recover after oversized request");
        }
        finally
        {
            await server.StopAsync();
            try { Directory.Delete(tmpRuntime, true); } catch { }
        }
    }

    private static async Task TestGracefulSingBoxShutdownAsync()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"akislink-stop-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            using (var ctrl = new RoutingController(tmpDir, tmpDir))
            {
                await ctrl.StopAsync();
                Assert(ctrl.CurrentStatus.Phase == "STOPPED", $"Expected STOPPED, got {ctrl.CurrentStatus.Phase}");
            }

            if (string.IsNullOrWhiteSpace(_singBoxPath) || !File.Exists(_singBoxPath)) return;

            var (freePort, _) = SingBoxConfigBuilder.AllocateLoopbackApiCredentials();
            string cfgPath = Path.Combine(tmpDir, "loopback-test.json");
            string outLog = Path.Combine(tmpDir, "out.log");
            string errLog = Path.Combine(tmpDir, "err.log");
            string cfgJson = $$"""
                {
                  "log": { "level": "info" },
                  "inbounds": [
                    { "type": "socks", "tag": "test-in", "listen": "127.0.0.1", "listen_port": {{freePort}} }
                  ],
                  "outbounds": [
                    { "type": "direct", "tag": "direct" }
                  ]
                }
                """;
            File.WriteAllText(cfgPath, cfgJson, new UTF8Encoding(false));

            using var proc = ProcessNative.StartHiddenConsoleProcess(_singBoxPath, $"run -c \"{cfgPath}\"", tmpDir, outLog, errLog);
            int pid = proc.Id;
            await Task.Delay(700);
            Assert(ProcessNative.IsProcessAlive(pid, "sing-box"), "sing-box did not stay running for graceful-stop test");

            // Simulate the exact race where the Process wrapper is disposed before stop runs.
            proc.Dispose();
            Assert(ProcessNative.IsProcessAlive(pid, "sing-box"), "Disposing Process wrapper should not hide live engine");

            if (Console.IsOutputRedirected) ProcessNative.DetachOwnConsole();
            var sw = Stopwatch.StartNew();
            bool stopped = await ProcessNative.TerminateGracefullyAsync(pid, 3500);
            sw.Stop();
            Assert(stopped && !ProcessNative.IsProcessAlive(pid, "sing-box"), $"sing-box PID {pid} survived graceful shutdown!");

            static string ReadShared(string path)
            {
                if (!File.Exists(path)) return "";
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                return sr.ReadToEnd();
            }
            string combined = ReadShared(outLog) + "\n" + ReadShared(errLog);
            Assert(combined.Contains("sing-box started", StringComparison.OrdinalIgnoreCase),
                $"Expected sing-box start log, got: {combined}");
            Console.WriteLine($"       (live sing-box stopped in {sw.ElapsedMilliseconds} ms; log tail: {combined.Trim().Replace("\r", "").Replace("\n", " | ")})");
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }
}
