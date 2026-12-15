using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace AkisLink.Core.Native;

public sealed record UsbRndisAdapter(string AdapterName, string Description, string LocalIpv4, string PhoneGatewayIpv4);

/// <summary>
/// Auto-detects Android USB Tethering (Remote NDIS / USB NCM / USB Ethernet) adapters on Windows
/// and extracts both the Windows interface alias and the phone's IPv4 gateway address.
/// </summary>
public static class UsbNetworkNative
{
    private static readonly string[] HighConfidenceTokens =
    [
        "Remote NDIS", "RNDIS", "Android", "USB Mobile", "USB NCM"
    ];

    private static readonly string[] SecondaryTokens =
    [
        "USB Ethernet", "NCM"
    ];

    private static readonly string[] ExcludeTokens =
    [
        "FCarriers", "AkisLink", "Wintun", "Hyper-V", "VMware", "VirtualBox", "TAP-Windows",
        "Tailscale", "WireGuard", "Bluetooth", "Wi-Fi", "Wireless", "802.11"
    ];

    public static bool IsUsableIpv4(IPAddress? addr)
    {
        if (addr == null || addr.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] b = addr.GetAddressBytes();
        if (b[0] == 0 || b[0] == 127) return false;
        if (b[0] == 169 && b[1] == 254) return false; // APIPA link-local
        return true;
    }

    public static int ScoreUsbTetherDescription(string? description, string? name = null)
    {
        string desc = description ?? "";
        string alias = name ?? "";
        if (string.IsNullOrWhiteSpace(desc) && string.IsNullOrWhiteSpace(alias)) return 0;
        foreach (string bad in ExcludeTokens)
        {
            if (desc.Contains(bad, StringComparison.OrdinalIgnoreCase) || alias.Contains(bad, StringComparison.OrdinalIgnoreCase))
                return 0;
        }
        foreach (string high in HighConfidenceTokens)
        {
            if (desc.Contains(high, StringComparison.OrdinalIgnoreCase)) return 2;
        }
        foreach (string sec in SecondaryTokens)
        {
            if (desc.Contains(sec, StringComparison.OrdinalIgnoreCase)) return 1;
        }
        return 0;
    }

    public static bool IsLikelyUsbTetherDescription(string? description, string? name = null) =>
        ScoreUsbTetherDescription(description, name) > 0;

    /// <summary>
    /// Returns all active USB tether adapter candidates ranked so true Android RNDIS/NCM interfaces
    /// come before generic USB-C Ethernet docks/dongles, excluding APIPA and 0.0.0.0 gateways.
    /// </summary>
    public static List<UsbRndisAdapter> FindCandidateUsbRndisAdapters()
    {
        var ranked = new List<(int Score, UsbRndisAdapter Adapter)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                int score = ScoreUsbTetherDescription(nic.Description, nic.Name);
                if (score <= 0) continue;

                var props = nic.GetIPProperties();
                var localIp = props.UnicastAddresses
                    .Select(a => a.Address)
                    .FirstOrDefault(IsUsableIpv4);
                var gwIp = props.GatewayAddresses
                    .Select(g => g.Address)
                    .FirstOrDefault(IsUsableIpv4);

                if (localIp != null && gwIp != null)
                {
                    ranked.Add((score, new UsbRndisAdapter(nic.Name, nic.Description, localIp.ToString(), gwIp.ToString())));
                }
            }
        }
        catch { }

        return ranked
            .OrderByDescending(x => x.Score)
            .Select(x => x.Adapter)
            .ToList();
    }

    public static UsbRndisAdapter? FindActiveUsbRndisAdapter() =>
        FindCandidateUsbRndisAdapters().FirstOrDefault();

    /// <summary>
    /// Finds a non-phone physical internet interface (e.g., home Ethernet or Wi-Fi) for SplitWire dual-network
    /// direct traffic so USB RNDIS's low Windows Ethernet metric doesn't hijack non-included apps.
    /// </summary>
    public static string? FindNonPhoneDirectInterface(string? excludeAdapterName)
    {
        try
        {
            var candidates = new List<(int Priority, string Name)>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                if (!string.IsNullOrWhiteSpace(excludeAdapterName) &&
                    nic.Name.Equals(excludeAdapterName, StringComparison.OrdinalIgnoreCase)) continue;
                if (nic.Name.StartsWith("FCarriers", StringComparison.OrdinalIgnoreCase) ||
                    nic.Name.StartsWith("AkisLink", StringComparison.OrdinalIgnoreCase) ||
                    nic.Description.Contains("Wintun", StringComparison.OrdinalIgnoreCase) ||
                    nic.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                    nic.Description.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
                    nic.Description.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase)) continue;

                var props = nic.GetIPProperties();
                bool hasIp = props.UnicastAddresses.Any(a => IsUsableIpv4(a.Address));
                bool hasGw = props.GatewayAddresses.Any(g => IsUsableIpv4(g.Address));
                if (!hasIp || !hasGw) continue;

                int priority = nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 2
                    : nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 1
                    : 0;
                candidates.Add((priority, nic.Name));
            }
            return candidates.OrderByDescending(c => c.Priority).Select(c => c.Name).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    public static bool IsAdapterStillUp(string adapterName, string? expectedGatewayIpv4 = null)
    {
        if (string.IsNullOrWhiteSpace(adapterName)) return false;
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.Name.Equals(adapterName, StringComparison.OrdinalIgnoreCase));
            if (nic == null) return false;
            if (string.IsNullOrWhiteSpace(expectedGatewayIpv4)) return true;

            var gwIp = nic.GetIPProperties().GatewayAddresses
                .Select(g => g.Address)
                .FirstOrDefault(IsUsableIpv4);
            return gwIp != null && string.Equals(gwIp.ToString(), expectedGatewayIpv4, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }
}
