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
    private static readonly string[] MatchTokens =
    [
        "Remote NDIS", "RNDIS", "USB Ethernet", "USB Mobile", "Android", "NCM"
    ];

    private static readonly string[] ExcludeTokens =
    [
        "AkisLink", "Wintun", "Hyper-V", "VMware", "VirtualBox", "TAP-Windows",
        "Tailscale", "WireGuard", "Bluetooth", "Wi-Fi", "Wireless", "802.11"
    ];

    public static bool IsLikelyUsbTetherDescription(string? description, string? name = null)
    {
        string desc = description ?? "";
        string alias = name ?? "";
        if (string.IsNullOrWhiteSpace(desc) && string.IsNullOrWhiteSpace(alias)) return false;
        foreach (string bad in ExcludeTokens)
        {
            if (desc.Contains(bad, StringComparison.OrdinalIgnoreCase) || alias.Contains(bad, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        foreach (string good in MatchTokens)
        {
            if (desc.Contains(good, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static UsbRndisAdapter? FindActiveUsbRndisAdapter()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                if (!IsLikelyUsbTetherDescription(nic.Description, nic.Name)) continue;

                var props = nic.GetIPProperties();
                var localIp = props.UnicastAddresses
                    .Select(a => a.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                var gwIp = props.GatewayAddresses
                    .Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);

                if (localIp != null && gwIp != null)
                {
                    return new UsbRndisAdapter(nic.Name, nic.Description, localIp.ToString(), gwIp.ToString());
                }
            }
        }
        catch { }
        return null;
    }

    public static bool IsAdapterStillUp(string adapterName)
    {
        if (string.IsNullOrWhiteSpace(adapterName)) return false;
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Any(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.Name.Equals(adapterName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }
}
