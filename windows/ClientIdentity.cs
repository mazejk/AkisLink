using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace SplitWireNative {
    public sealed class WifiInterfaceStatus {
        public Guid InterfaceGuid { get; set; }
        public string Description { get; set; }
        public bool IsConnected { get; set; }
        public string Ssid { get; set; }
    }

    public sealed class TelemetrySnapshot {
        public bool Available { get; set; }
        public long DownloadTotal { get; set; }
        public long UploadTotal { get; set; }
        public int ActiveConnections { get; set; }
    }

    public static class ClientIdentity {
        private static readonly Regex RxDownloadTotal = new Regex("\"downloadTotal\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);
        private static readonly Regex RxUploadTotal = new Regex("\"uploadTotal\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);
        private static readonly Regex RxConnectionId = new Regex("\"id\"\\s*:\\s*\"", RegexOptions.Compiled);

        public static void SaveTextAtomic(string path, string text) {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temporary, text, new UTF8Encoding(false));
                // Literal C# null avoids PowerShell 5.1's null-to-empty coercion.
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            } finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint length);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        // Query-only access also works for this user's elevated engine without
        // requesting module-memory access or running the GUI as administrator.
        public static string GetPath(int processId) {
            IntPtr handle = OpenProcess(0x1000, false, processId);
            if (handle == IntPtr.Zero) return null;
            try {
                uint length = 32768;
                var path = new StringBuilder((int)length);
                return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
            } finally { CloseHandle(handle); }
        }

        public static TelemetrySnapshot FetchTelemetry(int port, string secret) {
            var empty = new TelemetrySnapshot { Available = false };
            if (port < 1 || port > 65535) return empty;
            try {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/connections");
                req.Method = "GET";
                req.Proxy = null;
                req.Timeout = 500;
                req.ReadWriteTimeout = 500;
                req.KeepAlive = false;
                if (!string.IsNullOrEmpty(secret)) {
                    req.Headers["Authorization"] = "Bearer " + secret;
                }
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var stream = resp.GetResponseStream())
                using (var reader = new StreamReader(stream, Encoding.UTF8)) {
                    string body = reader.ReadToEnd();
                    long dl = 0, ul = 0;
                    var mDl = RxDownloadTotal.Match(body);
                    if (mDl.Success) long.TryParse(mDl.Groups[1].Value, out dl);
                    var mUl = RxUploadTotal.Match(body);
                    if (mUl.Success) long.TryParse(mUl.Groups[1].Value, out ul);
                    int conns = RxConnectionId.Matches(body).Count;
                    return new TelemetrySnapshot {
                        Available = true,
                        DownloadTotal = dl,
                        UploadTotal = ul,
                        ActiveConnections = conns
                    };
                }
            } catch {
                return empty;
            }
        }

        // Native WLAN API P/Invoke for locale-independent, zero-process-spawn Wi-Fi checks.
        private const int WlanIntfOpcodeCurrentConnection = 7;
        private const int WlanInterfaceStateConnected = 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_INTERFACE_INFO {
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

        public static WifiInterfaceStatus[] GetWifiInterfaces() {
            var results = new List<WifiInterfaceStatus>();
            IntPtr handle = IntPtr.Zero;
            IntPtr listPtr = IntPtr.Zero;
            try {
                uint negotiated;
                if (WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle) != 0) return results.ToArray();
                if (WlanEnumInterfaces(handle, IntPtr.Zero, out listPtr) != 0 || listPtr == IntPtr.Zero) return results.ToArray();

                int count = Marshal.ReadInt32(listPtr, 0);
                int itemSize = Marshal.SizeOf(typeof(WLAN_INTERFACE_INFO));
                IntPtr itemBase = IntPtr.Add(listPtr, 8);

                for (int i = 0; i < count; i++) {
                    IntPtr entryPtr = IntPtr.Add(itemBase, i * itemSize);
                    var info = (WLAN_INTERFACE_INFO)Marshal.PtrToStructure(entryPtr, typeof(WLAN_INTERFACE_INFO));
                    bool connected = info.isState == WlanInterfaceStateConnected;
                    string ssid = "";

                    if (connected) {
                        IntPtr connPtr = IntPtr.Zero;
                        try {
                            uint dataSize;
                            int valueType;
                            Guid guid = info.InterfaceGuid;
                            if (WlanQueryInterface(handle, ref guid, WlanIntfOpcodeCurrentConnection, IntPtr.Zero, out dataSize, out connPtr, out valueType) == 0 && connPtr != IntPtr.Zero && dataSize >= 556) {
                                int ssidLen = Marshal.ReadInt32(connPtr, 520);
                                if (ssidLen > 0 && ssidLen <= 32) {
                                    byte[] raw = new byte[ssidLen];
                                    Marshal.Copy(IntPtr.Add(connPtr, 524), raw, 0, ssidLen);
                                    ssid = Encoding.UTF8.GetString(raw);
                                }
                            }
                        } finally {
                            if (connPtr != IntPtr.Zero) WlanFreeMemory(connPtr);
                        }
                    }

                    results.Add(new WifiInterfaceStatus {
                        InterfaceGuid = info.InterfaceGuid,
                        Description = info.strInterfaceDescription ?? "",
                        IsConnected = connected,
                        Ssid = ssid
                    });
                }
            } catch {
                // Fall back to empty list if WLAN AutoConfig service is unavailable.
            } finally {
                if (listPtr != IntPtr.Zero) WlanFreeMemory(listPtr);
                if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
            }
            return results.ToArray();
        }
    }
}
