# Connection Modes & Upstreams

> **[← Home](Home.md)** • **[🇹🇷 Türkçe Bağlantı Modları](Baglanti-Modlari-ve-Cihazlar-TR.md)**

FCarriers gives you full flexibility over **how your PC talks to your phone** (Transport), **how Windows routes traffic** (Routing Mode), and **where your phone gets its internet** (Upstream Source).

---

## 1. Local Transport Modes (Phone ↔ PC)

| Mode | Speed & Latency | Requirements | Best For |
| --- | --- | --- | --- |
| **Wi-Fi Hotspot** *(Wi-Fi Direct)* | High (5 GHz preferred, auto-fallback to 2.4 GHz) | Phone Wi-Fi + Nearby Devices permission | Wireless everyday use & sharing with multiple devices (iPhone/Mac/TV/Console) |
| **USB Direct (No ADB)** *(RNDIS / NCM)* | **Fastest & lowest jitter** (direct USB Ethernet link) | USB cable + Android USB Tethering ON | Gaming, voice calls, large downloads, charging while sharing — **no USB debugging or `adb.exe` needed!** |
| **USB Cable (ADB)** *(Zero-Alloc UoT v2)* | Very fast (TCP + UDP multiplexed over USB) | USB cable + Developer Options + USB Debugging + `adb.exe` | Phones/carriers that hide or block Android's built-in USB Tethering toggle |

### Wi-Fi Hotspot Tips
- **Wi-Fi Band:** Default is **Auto (prefer 5 GHz)**. If your PC has an older Wi-Fi card or sits further away, switch to **2.4 GHz** in Android Settings.
- **1-Click Join Wi-Fi:** On Windows, click **Join Wi-Fi…** and enter your phone's 8-character password. FCarriers configures and connects Windows WLAN automatically via native Win32 APIs.
- **Auto-Disconnect on Network Change:** If you switch your PC from `DIRECT-FC-FCarriers` to another Wi-Fi network (such as home Wi-Fi or campus `eduroam`), FCarriers automatically stops routing cleanly so your internet never gets stuck.

### USB Direct (No ADB) Setup
1. Connect phone to PC via USB cable.
2. Enable **USB Tethering** in Android Settings (in FCarriers Android, selecting **USB Direct / USB Cable** shows a direct **"Open phone USB Tethering settings"** shortcut button).
3. Tap **Start USB Direct sharing** on the phone. FCarriers detects the active `rndis0` / `ncm0` / `usb0` interface and binds directly to its private IPv4 address.
4. Select **USB Direct (No ADB)** on Windows and click **Connect**. FCarriers automatically detects the Windows Remote NDIS / Android USB Ethernet adapter and gateway IP — no manual IP entry required!

### USB Cable (ADB) Setup
1. Enable **Developer Options** and **USB Debugging** on your phone.
2. Connect via USB and accept the **"Allow USB debugging"** fingerprint prompt on your phone.
3. Install Android `platform-tools` (or set a custom `adb.exe` path under **Settings → Advanced**).
4. Select **USB ADB** on both devices and start sharing. FCarriers runs `adb forward tcp:1080 tcp:1080` and uses a zero-allocation **UDP-over-TCP v2** relay so both TCP and UDP (DNS, Discord voice, gaming) work cleanly over a single USB cable.

---

## 2. Windows Routing Modes

Switchable under **Settings → Routing Mode & Background Service** (Advanced Mode):

### Full Device (TUN Adapter) — *Recommended*
- Creates a temporary virtual Wintun network adapter managed by `sing-box 1.14.2`.
- Routes **all Windows apps, online games, Discord voice, Steam, WSL, and system traffic** (both TCP and UDP) through your phone.
- Supports **SplitWire Dual-Network Mode**, **Ad & Telemetry Blocker**, **Data Saver**, **DNS-over-HTTPS**, and **Live Speed Graph**.
- Install the optional **Background Routing Service** once to connect/disconnect with **zero UAC popups**.

### System Proxy Only (No Admin Needed)
- Sets Windows' per-user WinINET HTTP proxy (`127.0.0.1:8080` or phone's `:8080`) with crash-safe registry backup and automatic restore on disconnect or app exit.
- **Zero Windows Administrator rights required!** Ideal for locked work, library, or school computers where installing services or virtual network adapters is blocked.
- Works automatically with Chrome, Edge, Firefox (system proxy), Electron apps, and proxy-aware tools.
- Requires **HTTP/HTTPS & Auto-Proxy (:8080)** enabled on the phone (enabled by default).

---

## 3. Android Upstream Sources (Phone Internet Source)

Configurable under **Android Settings → Internet source (Upstream)** (Advanced Mode):

| Upstream | What It Does | Great Use Cases |
| --- | --- | --- |
| **Mobile Data** *(Default)* | Binds sockets strictly to your cellular interface (`TRANSPORT_CELLULAR`). Seamlessly survives 5G ↔ 4G tower handoffs (8-second grace period) without dropping your PC! | Everyday mobile internet sharing |
| **Wi-Fi Repeater** | Binds outgoing traffic to your phone's active Wi-Fi connection while broadcasting a separate Wi-Fi Direct / USB link to your PC. | Sharing hotel/dorm Wi-Fi (bypassing 1-device captive portal limits) or using your phone as a USB Wi-Fi adapter for a desktop PC |
| **Share Active Phone VPN** | Uses Android's default system route instead of bypassing VPN interfaces, forwarding PC traffic through whatever VPN is running on your phone (WireGuard, Cloudflare WARP, OpenVPN, etc.). | Sharing a mobile-only VPN subscription with your PC, console, or Smart TV without installing VPN software on them |
