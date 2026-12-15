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
    private const int WlanInterfaceStateAssociating = 5;
    private const int WlanInterfaceStateDiscovering = 6;
    private const int WlanInterfaceStateAuthenticating = 7;
    private const uint WlanProfileUser = 2;
    private const uint WlanAvailableNetworkConnected = 1;
    private const uint WlanAvailableNetworkHasProfile = 2;
    private const int WlanAvailableNetworkStructSize = 628;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_INTERFACE_INFO
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strInterfaceDescription;
        public int isState;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_PROFILE_INFO
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strProfileName;
        public uint dwFlags;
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
    private static extern uint WlanGetProfileList(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr reserved, out IntPtr profileList);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetAvailableNetworkList(IntPtr clientHandle, ref Guid interfaceGuid, uint flags, IntPtr reserved, out IntPtr availableNetworkList);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanScan(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr dot11Ssid, IntPtr ieData, IntPtr reserved);
    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);

    public static string BuildWpa2ProfileXml(string ssid, string passphrase, bool autoConnect = false)
    {
        string safeSsid = ssid.Trim();
        string hexSsid = Convert.ToHexString(Encoding.UTF8.GetBytes(safeSsid));
        string xmlName = SecurityElement.Escape(safeSsid) ?? safeSsid;
        string xmlKey = SecurityElement.Escape(passphrase) ?? passphrase;
        string connMode = autoConnect ? "auto" : "manual";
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
                  <connectionMode>{connMode}</connectionMode>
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

    public static (bool Success, string Detail) ConnectToWifi(string ssid, string passphrase, string? preferredAdapterAlias = null, bool autoConnect = true)
    {
        var interfaces = GetWifiInterfaces();
        if (interfaces.Length == 0) return (false, "NO_WIFI_ADAPTER");

        var target = PickPreferredInterface(interfaces, preferredAdapterAlias);
        string cleanSsid = ssid.Trim();
        string profileXml = BuildWpa2ProfileXml(cleanSsid, passphrase, autoConnect);
        IntPtr handle = IntPtr.Zero;
        try
        {
            uint openErr = WlanOpenHandle(2, IntPtr.Zero, out _, out handle);
            if (openErr != 0) return (false, $"WLAN_OPEN_{openErr}");

            Guid guid = target.InterfaceGuid;
            // Save as all-user profile first so both the user session and AkisLinkService (LocalSystem) can auto-join.
            uint setErr = WlanSetProfile(handle, ref guid, 0, profileXml, null, overwrite: true, IntPtr.Zero, out uint reason);
            if (setErr != 0)
            {
                // Fall back to per-user profile if Group Policy restricts all-user WLAN profiles.
                setErr = WlanSetProfile(handle, ref guid, WlanProfileUser, profileXml, null, overwrite: true, IntPtr.Zero, out reason);
                if (setErr != 0) return (false, $"WLAN_PROFILE_{setErr}_{reason}");
            }

            var connParams = new WLAN_CONNECTION_PARAMETERS
            {
                wlanConnectionMode = 0, // wlan_connection_mode_profile
                strProfile = cleanSsid,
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

    public static AvailableWifiNetwork[] GetAvailableNetworks(string? preferredAdapterAlias = null)
    {
        var interfaces = SelectCandidateInterfaces(GetWifiInterfaces(), preferredAdapterAlias);
        if (interfaces.Length == 0) return [];

        var byKey = new Dictionary<(Guid, string), AvailableWifiNetwork>();
        IntPtr handle = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0) return [];
            foreach (var iface in interfaces)
            {
                ReadAvailableNetworksForInterface(handle, iface, byKey);
            }
        }
        catch { }
        finally
        {
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }
        return byKey.Values.ToArray();
    }

    public static string[] GetSavedProfileNames(Guid interfaceGuid)
    {
        IntPtr handle = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0) return [];
            return ReadSavedProfileNames(handle, interfaceGuid);
        }
        catch
        {
            return [];
        }
        finally
        {
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }
    }

    public static bool HasSavedProfile(string ssid, string? preferredAdapterAlias = null)
    {
        string cleanSsid = (ssid ?? "").Trim();
        if (string.IsNullOrEmpty(cleanSsid)) return false;

        var interfaces = SelectCandidateInterfaces(GetWifiInterfaces(), preferredAdapterAlias);
        if (interfaces.Length == 0) return false;

        IntPtr handle = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0) return false;
            foreach (var iface in interfaces)
            {
                if (ResolveSavedProfileName(handle, iface, cleanSsid) != null) return true;
            }
        }
        catch { }
        finally
        {
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }
        return false;
    }

    public static bool RequestWifiScan(string? preferredAdapterAlias = null)
    {
        var interfaces = SelectCandidateInterfaces(GetWifiInterfaces(), preferredAdapterAlias);
        if (interfaces.Length == 0) return false;

        IntPtr handle = IntPtr.Zero;
        bool anyOk = false;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0) return false;
            foreach (var iface in interfaces)
            {
                if (iface.IsConnecting) continue;
                Guid guid = iface.InterfaceGuid;
                if (WlanScan(handle, ref guid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0)
                {
                    anyOk = true;
                }
            }
        }
        catch { }
        finally
        {
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }
        return anyOk;
    }

    public static (bool Success, string Detail) ConnectToSavedProfile(string ssid, string? preferredAdapterAlias = null, bool skipIfConnecting = true)
    {
        string cleanSsid = (ssid ?? "").Trim();
        if (string.IsNullOrEmpty(cleanSsid)) return (false, "SSID_INVALID");

        var interfaces = SelectCandidateInterfaces(GetWifiInterfaces(), preferredAdapterAlias);
        if (interfaces.Length == 0) return (false, "NO_WIFI_ADAPTER");

        var already = interfaces.FirstOrDefault(i => i.IsConnected && string.Equals(i.Ssid, cleanSsid, StringComparison.Ordinal));
        if (already != null) return (true, "ALREADY_CONNECTED");

        if (skipIfConnecting && interfaces.Any(i => i.IsConnecting))
        {
            return (true, "CONNECTING");
        }

        IntPtr handle = IntPtr.Zero;
        try
        {
            uint openErr = WlanOpenHandle(2, IntPtr.Zero, out _, out handle);
            if (openErr != 0) return (false, $"WLAN_OPEN_{openErr}");

            WifiInterfaceStatus? chosen = null;
            string? profileName = null;
            foreach (var iface in interfaces)
            {
                string? found = ResolveSavedProfileName(handle, iface, cleanSsid);
                if (found != null)
                {
                    chosen = iface;
                    profileName = found;
                    break;
                }
            }
            if (chosen == null || string.IsNullOrEmpty(profileName))
            {
                return (false, "NO_SAVED_PROFILE");
            }

            Guid guid = chosen.InterfaceGuid;
            var connParams = new WLAN_CONNECTION_PARAMETERS
            {
                wlanConnectionMode = 0, // wlan_connection_mode_profile
                strProfile = profileName,
                pDot11Ssid = IntPtr.Zero,
                pDesiredBssidList = IntPtr.Zero,
                dot11BssType = 1, // dot11_BSS_type_infrastructure
                dwFlags = 0
            };
            uint connErr = WlanConnect(handle, ref guid, ref connParams, IntPtr.Zero);
            return connErr == 0 ? (true, chosen.AdapterName) : (false, $"WLAN_CONNECT_{connErr}");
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

    private static WifiInterfaceStatus PickPreferredInterface(WifiInterfaceStatus[] interfaces, string? preferredAdapterAlias)
    {
        if (!string.IsNullOrWhiteSpace(preferredAdapterAlias)
            && !preferredAdapterAlias.Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            var match = interfaces.FirstOrDefault(i => i.AdapterName.Equals(preferredAdapterAlias, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return interfaces[0];
    }

    private static WifiInterfaceStatus[] SelectCandidateInterfaces(WifiInterfaceStatus[] interfaces, string? preferredAdapterAlias)
    {
        if (interfaces.Length == 0) return [];
        if (!string.IsNullOrWhiteSpace(preferredAdapterAlias)
            && !preferredAdapterAlias.Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            var match = interfaces.FirstOrDefault(i => i.AdapterName.Equals(preferredAdapterAlias, StringComparison.OrdinalIgnoreCase));
            if (match != null) return [match];
        }
        return interfaces;
    }

    public static string? MatchSavedProfileName(string targetSsid, IEnumerable<string> profileNames)
    {
        string cleanSsid = (targetSsid ?? "").Trim();
        if (string.IsNullOrEmpty(cleanSsid)) return null;

        string? suffixedMatch = null;
        string prefix = cleanSsid + " ";
        foreach (string p in profileNames)
        {
            if (string.Equals(p, cleanSsid, StringComparison.Ordinal)) return p;
            if (suffixedMatch == null
                && p.StartsWith(prefix, StringComparison.Ordinal)
                && p.Length > prefix.Length
                && p.AsSpan(prefix.Length).ToString().All(char.IsDigit))
            {
                suffixedMatch = p;
            }
        }
        return suffixedMatch;
    }

    public static AvailableWifiNetwork? ParseAvailableNetworkEntry(IntPtr entryPtr, Guid interfaceGuid, string adapterName)
    {
        int bssCount = Marshal.ReadInt32(entryPtr, 552);
        uint flags = (uint)Marshal.ReadInt32(entryPtr, 620);
        bool isConnected = (flags & WlanAvailableNetworkConnected) != 0;
        bool hasProfile = (flags & WlanAvailableNetworkHasProfile) != 0;
        if (bssCount <= 0 && !isConnected) return null;

        int ssidLen = Marshal.ReadInt32(entryPtr, 512);
        if (ssidLen <= 0 || ssidLen > 32) return null;

        byte[] raw = new byte[ssidLen];
        Marshal.Copy(IntPtr.Add(entryPtr, 516), raw, 0, ssidLen);
        string ssid = Encoding.UTF8.GetString(raw);
        if (string.IsNullOrEmpty(ssid)) return null;

        string profileName = ReadFixedUnicodeString(entryPtr, 256);
        if (!string.IsNullOrEmpty(profileName)) hasProfile = true;
        uint signal = (uint)Math.Clamp(Marshal.ReadInt32(entryPtr, 604), 0, 100);

        return new AvailableWifiNetwork
        {
            Ssid = ssid,
            ProfileName = profileName,
            HasProfile = hasProfile,
            IsConnected = isConnected,
            SignalQuality = signal,
            InterfaceGuid = interfaceGuid,
            AdapterName = adapterName
        };
    }

    private static string? ResolveSavedProfileName(IntPtr handle, WifiInterfaceStatus iface, string cleanSsid)
    {
        var availMap = new Dictionary<(Guid, string), AvailableWifiNetwork>();
        ReadAvailableNetworksForInterface(handle, iface, availMap);
        if (availMap.TryGetValue((iface.InterfaceGuid, cleanSsid), out var avail)
            && !string.IsNullOrWhiteSpace(avail.ProfileName))
        {
            return avail.ProfileName;
        }

        return MatchSavedProfileName(cleanSsid, ReadSavedProfileNames(handle, iface.InterfaceGuid));
    }

    private static string[] ReadSavedProfileNames(IntPtr handle, Guid interfaceGuid)
    {
        IntPtr listPtr = IntPtr.Zero;
        try
        {
            Guid guid = interfaceGuid;
            if (WlanGetProfileList(handle, ref guid, IntPtr.Zero, out listPtr) != 0 || listPtr == IntPtr.Zero)
                return [];

            int count = Marshal.ReadInt32(listPtr, 0);
            if (count <= 0 || count > 4096) return [];

            int itemSize = Marshal.SizeOf<WLAN_PROFILE_INFO>();
            IntPtr itemBase = IntPtr.Add(listPtr, 8);
            var names = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WLAN_PROFILE_INFO>(IntPtr.Add(itemBase, i * itemSize));
                if (!string.IsNullOrWhiteSpace(info.strProfileName))
                {
                    names.Add(info.strProfileName);
                }
            }
            return names.ToArray();
        }
        catch
        {
            return [];
        }
        finally
        {
            if (listPtr != IntPtr.Zero) WlanFreeMemory(listPtr);
        }
    }

    private static void ReadAvailableNetworksForInterface(
        IntPtr handle,
        WifiInterfaceStatus iface,
        Dictionary<(Guid, string), AvailableWifiNetwork> byKey)
    {
        IntPtr netListPtr = IntPtr.Zero;
        try
        {
            Guid guid = iface.InterfaceGuid;
            if (WlanGetAvailableNetworkList(handle, ref guid, 0, IntPtr.Zero, out netListPtr) != 0 || netListPtr == IntPtr.Zero)
                return;

            int count = Marshal.ReadInt32(netListPtr, 0);
            if (count <= 0 || count > 4096) return;

            IntPtr itemBase = IntPtr.Add(netListPtr, 8);
            for (int i = 0; i < count; i++)
            {
                IntPtr entryPtr = IntPtr.Add(itemBase, i * WlanAvailableNetworkStructSize);
                var parsed = ParseAvailableNetworkEntry(entryPtr, iface.InterfaceGuid, iface.AdapterName);
                if (parsed == null) continue;

                var key = (iface.InterfaceGuid, parsed.Ssid);
                if (byKey.TryGetValue(key, out var existing))
                {
                    byKey[key] = new AvailableWifiNetwork
                    {
                        Ssid = parsed.Ssid,
                        ProfileName = !string.IsNullOrEmpty(existing.ProfileName) ? existing.ProfileName : parsed.ProfileName,
                        HasProfile = existing.HasProfile || parsed.HasProfile,
                        IsConnected = existing.IsConnected || parsed.IsConnected,
                        SignalQuality = Math.Max(existing.SignalQuality, parsed.SignalQuality),
                        InterfaceGuid = iface.InterfaceGuid,
                        AdapterName = iface.AdapterName
                    };
                }
                else
                {
                    byKey[key] = parsed;
                }
            }
        }
        catch { }
        finally
        {
            if (netListPtr != IntPtr.Zero) WlanFreeMemory(netListPtr);
        }
    }

    private static string ReadFixedUnicodeString(IntPtr ptr, int maxChars)
    {
        string raw = Marshal.PtrToStringUni(ptr, maxChars) ?? "";
        int nullIdx = raw.IndexOf('\0');
        return nullIdx >= 0 ? raw[..nullIdx] : raw;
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
                bool connecting = info.isState is WlanInterfaceStateAssociating or WlanInterfaceStateDiscovering or WlanInterfaceStateAuthenticating;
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
                    IsConnecting = connecting,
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

    /// <summary>
    /// Checks whether a specific Wi-Fi NIC is operationally up using IP Helper APIs only
    /// (does NOT invoke wlanapi.dll, so Windows 11 24H2 does NOT show the Location icon).
    /// </summary>
    public static bool IsWifiAdapterUpNoLocation(Guid interfaceGuid, string? adapterName = null)
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                bool match = (interfaceGuid != Guid.Empty && Guid.TryParse(nic.Id, out var g) && g == interfaceGuid)
                             || (!string.IsNullOrWhiteSpace(adapterName) && nic.Name.Equals(adapterName, StringComparison.OrdinalIgnoreCase));
                if (!match) continue;
                return nic.OperationalStatus == OperationalStatus.Up;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Returns true if any Wireless80211 adapter is currently operationally up,
    /// without invoking wlanapi.dll (avoids triggering Windows 11 24H2 Location indicator).
    /// </summary>
    public static bool HasAnyWifiAdapterUpNoLocation()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                    && nic.OperationalStatus == OperationalStatus.Up)
                {
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    public static string[] ListWifiAdapterNames()
    {
        var names = new List<string> { "Auto" };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Auto" };
        try
        {
            // Pure NetworkInterface enumeration avoids triggering Windows 11 24H2 Location indicator on startup.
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
