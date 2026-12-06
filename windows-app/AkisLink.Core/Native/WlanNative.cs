using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using AkisLink.Core.Models;

namespace AkisLink.Core.Native;

public static class WlanNative
{
    private const int WlanIntfOpcodeCurrentConnection = 7;
    private const int WlanInterfaceStateConnected = 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_INTERFACE_INFO
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strInterfaceDescription;
        public int isState;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);
    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opCode, IntPtr reserved, out uint dataSize, out IntPtr data, out int opcodeValueType);
    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);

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
