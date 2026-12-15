using System.Text.Json.Serialization;

namespace AkisLink.Core.Models;

public sealed class AppSettings
{
    [JsonPropertyName("connectionMode")]
    public string ConnectionMode { get; set; } = "wifi";

    [JsonPropertyName("routingMode")]
    public string RoutingMode { get; set; } = "tun";

    [JsonPropertyName("adbPath")]
    public string AdbPath { get; set; } = "";

    [JsonPropertyName("ssid")]
    public string Ssid { get; set; } = "DIRECT-FC-FCarriers";

    [JsonPropertyName("phoneAddress")]
    public string PhoneAddress { get; set; } = "192.168.49.1";

    [JsonPropertyName("port")]
    public int Port { get; set; } = 1080;

    [JsonPropertyName("interfaceAlias")]
    public string InterfaceAlias { get; set; } = "Auto";

    [JsonPropertyName("ipv6")]
    public bool EnableIPv6 { get; set; } = false;

    [JsonPropertyName("dnsPreset")]
    public string DnsPreset { get; set; } = "cloudflare";

    [JsonPropertyName("customDohUrl")]
    public string CustomDohUrl { get; set; } = "";

    [JsonPropertyName("mtu")]
    public int Mtu { get; set; } = 1400;

    [JsonPropertyName("bypassLan")]
    public bool BypassLan { get; set; } = true;

    [JsonPropertyName("blockQuic")]
    public bool BlockQuic { get; set; } = false;

    [JsonPropertyName("dataSaver")]
    public bool DataSaver { get; set; } = false;

    [JsonPropertyName("blockAds")]
    public bool BlockAds { get; set; } = false;

    [JsonPropertyName("tunStack")]
    public string TunStack { get; set; } = "mixed";

    [JsonPropertyName("splitTunnelMode")]
    public string SplitTunnelMode { get; set; } = "exclude";

    [JsonPropertyName("bypassApps")]
    public string BypassApps { get; set; } = "";

    [JsonPropertyName("language")]
    public string Language { get; set; } = "en";

    [JsonPropertyName("minimizeToTray")]
    public bool MinimizeToTray { get; set; } = true;

    [JsonPropertyName("theme")]
    public string Theme { get; set; } = "system";

    [JsonPropertyName("simpleMode")]
    public bool SimpleMode { get; set; } = true;

    [JsonPropertyName("setupCompleted")]
    public bool SetupCompleted { get; set; } = false;

    [JsonPropertyName("activeProfileName")]
    public string ActiveProfileName { get; set; } = "";

    [JsonPropertyName("autoConnect")]
    public bool AutoConnect { get; set; } = false;

    [JsonPropertyName("startWithWindows")]
    public bool StartWithWindows { get; set; } = false;

    [JsonPropertyName("sessionDataLimitGb")]
    public int SessionDataLimitGb { get; set; } = 0;

    [JsonPropertyName("autoDisconnectOnLimit")]
    public bool AutoDisconnectOnLimit { get; set; } = false;

    public string ConnectionFingerprint() => string.Join("|",
        ConnectionMode, RoutingMode, TunStack, SplitTunnelMode, AdbPath, Ssid, PhoneAddress, Port, InterfaceAlias,
        EnableIPv6, DnsPreset, CustomDohUrl, Mtu, BypassLan, BlockQuic, DataSaver, BlockAds, BypassApps);

    public AppSettings Clone() => new()
    {
        ConnectionMode = ConnectionMode,
        RoutingMode = RoutingMode,
        TunStack = TunStack,
        SplitTunnelMode = SplitTunnelMode,
        AdbPath = AdbPath,
        Ssid = Ssid,
        PhoneAddress = PhoneAddress,
        Port = Port,
        InterfaceAlias = InterfaceAlias,
        EnableIPv6 = EnableIPv6,
        DnsPreset = DnsPreset,
        CustomDohUrl = CustomDohUrl,
        Mtu = Mtu,
        BypassLan = BypassLan,
        BlockQuic = BlockQuic,
        DataSaver = DataSaver,
        BlockAds = BlockAds,
        BypassApps = BypassApps,
        Language = Language,
        MinimizeToTray = MinimizeToTray,
        Theme = Theme,
        SimpleMode = SimpleMode,
        SetupCompleted = SetupCompleted,
        ActiveProfileName = ActiveProfileName,
        AutoConnect = AutoConnect,
        StartWithWindows = StartWithWindows,
        SessionDataLimitGb = SessionDataLimitGb,
        AutoDisconnectOnLimit = AutoDisconnectOnLimit
    };
}
