using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using AkisLink.Core.Models;

namespace AkisLink.Core.Native;

public static class WlanNative
{
    private const int WlanIntfOpcodeCurrentConnection = 7;
    private const int WlanInterfaceStateConnected = 1;
    private const uint WlanProfileUser = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_INTERFACE_INFO
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strInterfaceDescription;
        public int isState;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_CONNECTION_PARAMETERS
    {
        public int wlanConnectionMode;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? strProfile;
        public IntPtr pDot11Ssid;
        public IntPtr pDesiredBssidList;
        public int dot11BssType;
        public uint dwFlags;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opCode, IntPtr reserved, out uint dataSize, out IntPtr data, out int opcodeValueType);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint WlanSetProfile(IntPtr clientHandle, ref Guid interfaceGuid, uint flags, string profileXml, string? allUserProfileSecurity, bool overwrite, IntPtr reserved, out uint reasonCode);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint WlanConnect(IntPtr clientHandle, ref Guid interfaceGuid, ref WLAN_CONNECTION_PARAMETERS connectionParameters, IntPtr reserved);
    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);

    public static string BuildWpa2ProfileXml(string ssid, string passphrase)
    {
        string safeSsid = ssid.Trim();
        string hexSsid = Convert.ToHexString(Encoding.UTF8.GetBytes(safeSsid));
        string xmlName = SecurityElement.Escape(safeSsid) ?? safeSsid;
        string xmlKey = SecurityElement.Escape(passphrase) ?? passphrase;
        return $"""
                <?xml version="1.0"?>
                <WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1">
                  <name>{xmlName}</name>
                  <SSIDConfig>
                    <SSID>
                      <hex>{hexSsid}</hex>
                      <name>{xmlName}</name>
                    </SSID>
                    <nonBroadcast>false</nonBroadcast>
                  </SSIDConfig>
                  <connectionType>ESS</connectionType>
                  <connectionMode>manual</connectionMode>
                  <MSM>
                    <security>
                      <authEncryption>
                        <authentication>WPA2PSK</authentication>
                        <encryption>AES</encryption>
                        <useOneX>false</useOneX>
                      </authEncryption>
                      <sharedKey>
                        <keyType>passPhrase</keyType>
                        <protected>false</protected>
                        <keyMaterial>{xmlKey}</keyMaterial>
                      </sharedKey>
                    </security>
                  </MSM>
                </WLANProfile>
                """;
    }

    public static (bool Success, string Detail) ConnectToWifi(string ssid, string passphrase, string? preferredAdapterAlias = null)
    {
        var interfaces = GetWifiInterfaces();
        if (interfaces.Length == 0) return (false, "NO_WIFI_ADAPTER");

        var target = (!string.IsNullOrWhiteSpace(preferredAdapterAlias)
                      && !preferredAdapterAlias.Equals("Auto", StringComparison.OrdinalIgnoreCase))
            ? interfaces.FirstOrDefault(i => i.AdapterName.Equals(preferredAdapterAlias, StringComparison.OrdinalIgnoreCase)) ?? interfaces[0]
            : interfaces[0];

        string profileXml = BuildWpa2ProfileXml(ssid, passphrase);
        IntPtr handle = IntPtr.Zero;
        try
        {
            uint openErr = WlanOpenHandle(2, IntPtr.Zero, out _, out handle);
            if (openErr != 0) return (false, $"WLAN_OPEN_{openErr}");

            Guid guid = target.InterfaceGuid;
            uint setErr = WlanSetProfile(handle, ref guid, WlanProfileUser, profileXml, null, overwrite: true, IntPtr.Zero, out uint reason);
            if (setErr != 0)
            {
                // Retry with all-user profile flag (0) if user-profile flag is unsupported on this adapter
                setErr = WlanSetProfile(handle, ref guid, 0, profileXml, null, overwrite: true, IntPtr.Zero, out reason);
                if (setErr != 0) return (false, $"WLAN_PROFILE_{setErr}_{reason}");
            }

            var connParams = new WLAN_CONNECTION_PARAMETERS
            {
                wlanConnectionMode = 0, // wlan_connection_mode_profile
                strProfile = ssid.Trim(),
                pDot11Ssid = IntPtr.Zero,
                pDesiredBssidList = IntPtr.Zero,
                dot11BssType = 1, // dot11_BSS_type_infrastructure
                dwFlags = 0
            };
            uint connErr = WlanConnect(handle, ref guid, ref connParams, IntPtr.Zero);
            return connErr == 0 ? (true, target.AdapterName) : (false, $"WLAN_CONNECT_{connErr}");
        }
        catch (Exception ex)
        {
            return (false, ex.GetType().Name);
        }
        finally
        {
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }
    }

    public static WifiInterfaceStatus[] GetWifiInterfaces()
    {
        var results = new List<WifiInterfaceStatus>();
        var nicByGuid = new Dictionary<Guid, string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (Guid.TryParse(nic.Id, out var g))
                {
                    nicByGuid[g] = nic.Name;
                }
            }
        }
        catch { }

        IntPtr handle = IntPtr.Zero;
        IntPtr listPtr = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0) return results.ToArray();
            if (WlanEnumInterfaces(handle, IntPtr.Zero, out listPtr) != 0 || listPtr == IntPtr.Zero) return results.ToArray();

            int count = Marshal.ReadInt32(listPtr, 0);
            int itemSize = Marshal.SizeOf<WLAN_INTERFACE_INFO>();
            IntPtr itemBase = IntPtr.Add(listPtr, 8);

            for (int i = 0; i < count; i++)
            {
                IntPtr entryPtr = IntPtr.Add(itemBase, i * itemSize);
                var info = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(entryPtr);
                bool connected = info.isState == WlanInterfaceStateConnected;
                string ssid = "";

                if (connected)
                {
                    IntPtr connPtr = IntPtr.Zero;
                    try
                    {
                        Guid guid = info.InterfaceGuid;
                        if (WlanQueryInterface(handle, ref guid, WlanIntfOpcodeCurrentConnection, IntPtr.Zero, out uint dataSize, out connPtr, out _) == 0
                            && connPtr != IntPtr.Zero && dataSize >= 556)
                        {
                            int ssidLen = Marshal.ReadInt32(connPtr, 520);
                            if (ssidLen > 0 && ssidLen <= 32)
                            {
                                byte[] raw = new byte[ssidLen];
                                Marshal.Copy(IntPtr.Add(connPtr, 524), raw, 0, ssidLen);
                                ssid = Encoding.UTF8.GetString(raw);
                            }
                        }
                    }
                    finally
                    {
                        if (connPtr != IntPtr.Zero) WlanFreeMemory(connPtr);
                    }
                }

                nicByGuid.TryGetValue(info.InterfaceGuid, out var adapterName);
                results.Add(new WifiInterfaceStatus
                {
                    InterfaceGuid = info.InterfaceGuid,
                    Description = info.strInterfaceDescription ?? "",
                    AdapterName = adapterName ?? "",
                    IsConnected = connected,
                    Ssid = ssid
                });
            }
        }
        catch { }
        finally
        {
            if (listPtr != IntPtr.Zero) WlanFreeMemory(listPtr);
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }

        return results.ToArray();
    }

    public static string[] ListWifiAdapterNames()
    {
        var names = new List<string> { "Auto" };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Auto" };
        foreach (var w in GetWifiInterfaces())
        {
            if (!string.IsNullOrWhiteSpace(w.AdapterName) && seen.Add(w.AdapterName))
            {
                names.Add(w.AdapterName);
            }
        }
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && seen.Add(nic.Name))
                {
                    names.Add(nic.Name);
                }
            }
        }
        catch { }
        return names.ToArray();
    }
}
