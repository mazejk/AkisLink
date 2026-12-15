# SplitWire & Performance Tuning

> **[← Home](Home.md)** • **[🇹🇷 Türkçe SplitWire & Performans](DPI-SplitWire-ve-Performans-TR.md#splitwire-ve-performans)**

FCarriers is tuned out of the box for high throughput and low latency, and includes power-user tools to keep gaming ping steady, save cellular data, or route **only** specific apps through your phone.

---

## SplitWire Dual-Network Mode (Include-Only Routing)

Have fast home Ethernet/Wi-Fi for gaming and downloads, and want **only** Discord or your browser routed through your phone (with optional DPI bypass)?

1. Switch Windows FCarriers to **Advanced Mode** (top-right button) → **Settings → Advanced**.
2. Set **Split-tunnel mode** to:
   **SplitWire Mode • ONLY listed apps via phone (rest stay on Wi-Fi/Ethernet)**.
3. Add your target apps:
   - Click **+ Discord** *(adds `Discord.exe, DiscordPTB.exe, DiscordCanary.exe, Update.exe`)*,
   - Click **+ Browsers** *(adds Chrome, Edge, Firefox, Brave, Opera, Vivaldi)*, or
   - Click **Pick running apps…** to open the **Visual Running-Apps Picker** and check any currently running `.exe`!
4. Click **Save for next connection** and connect (works brilliantly over **USB Direct** while your PC stays on Ethernet/Wi-Fi!).

> **Exclude Mode (Default):** Sends **all** PC traffic through your phone **except** apps listed in the split-tunnel box (great for keeping local LAN tools or heavy updaters off mobile data).

---

## 1-Click Gaming / Low-Latency Preset (Windows)

Under **Settings → Advanced**, click **Gaming / Low-Latency preset** (then **Save**):
- **MTU `1380`** — Prevents packet fragmentation over cellular 4G/5G + Wi-Fi Direct/USB overhead.
- **TUN Stack: `Mixed`** — Fast native TCP + clean UDP handling (`endpoint_independent_nat: true` and `udp_timeout: 3m` are enabled automatically for game matchmaking & WebRTC voice!).
- **Data Saver: ON** — Blocks Windows Update, Delivery Optimization, OneDrive, and Microsoft Store background downloads so a surprise OS update never spikes your ping.
- **Ad & Telemetry Blocker: ON** — Drops ad/tracker/telemetry domains at the DNS/routing layer before they waste cellular packets.
- **Bypass Local LAN: ON** — Local printers, NAS, and router pages stay directly on your LAN.
- **Block QUIC: OFF** — Keeps UDP/443 fast for modern HTTP/3 and WebRTC. *(Turn **Block QUIC ON** only if a specific carrier throttles UDP/443.)*

---

## Windows Tuning Controls Explained

| Setting | Default | Notes |
| --- | --- | --- |
| **DNS Preset** | Cloudflare DoH (`1.1.1.1`) | Choices: Cloudflare DoH, Google DoH, Quad9 DoH, AdGuard DoH, Plain UDP DNS (`1.1.1.1:53` — lowest DNS latency), or Custom DoH HTTPS URL. DNS results are cached locally in `sing-box`. |
| **MTU** | `1400` | Valid range `1280–1500`. Try `1380` or `1360` if specific sites stall or voice packets fragment on mobile networks. |
| **TUN Stack** | `Mixed` | `Mixed`: balanced TCP/UDP speed. `gVisor`: maximum Windows 11 compatibility if you ever hit driver conflicts. `System`: native OS TCP stack. |
| **Data Saver** | **OFF** | When enabled, routes Windows Update, Store, Delivery Optimization, and OneDrive to block so they don't burn mobile quota. |
| **Block Ads & Telemetry** | OFF | Blocks common ad/tracker/telemetry domains across all routed apps. |
| **Bypass Local LAN** | ON | Keeps `192.168.x.x`, `10.x.x.x`, `172.16-31.x.x` direct. |
| **Block QUIC (UDP 443)** | OFF | Forces browsers back to TCP/443 — useful if a carrier interferes with QUIC or when using TCP-only DPI bypass strategies. |
| **IPv6 Destinations** | OFF *(experimental)* | Enable only if your cellular carrier provides real end-to-end IPv6 (check Android Help → Diagnostics). |

---

## Android Connection Stability Boost

Under **Android Settings → Connection Stability**, FCarriers includes two complementary stability features to keep your PC's latency smooth while your phone is sharing:

1. **Stability Boost** *(ON by default)*:
   - Raises the native forwarding worker thread priority (`THREAD_PRIORITY_DISPLAY`) so Android's scheduler prioritizes your forwarded packets over background phone tasks.
   - Sends a tiny 1-byte UDP keep-alive every 12 seconds over the active upstream network so the cellular modem stays warm in `RRC_CONNECTED` state instead of dropping to idle and causing 200–400 ms wake-up latency spikes during quiet browsing/gaming gaps.
2. **Limit phone background apps (Android Data Saver)** *(1-tap shortcut)*:
   - Opens Android's system **Data Saver / Unrestricted Data** settings directly for FCarriers.
   - Turning on Android's system Data Saver while leaving **FCarriers unrestricted** prevents Instagram, Google Photos backup, Play Store updates, and other background phone apps from stealing bandwidth while you share!

---

## Under-the-Hood Throughput Optimizations (v3.0.0)
- **512 KB UDP socket buffers** in native `ByeDPI` (`proxy.c`) for smooth voice/gaming bursts.
- **Zero-allocation UoT v2 frame encoder** + **60-second DNS cache** + **1 MB UDP / 256 KB TCP buffers** in USB ADB mode (`UotUsbRelay`).
- **64 KB relay buffers** in the `:8080` HTTP/HTTPS bridge (`HttpProxyBridge`).
- **Endpoint-Independent NAT (`true`)** + **3-minute UDP timeout** in `sing-box` TUN configs for reliable NAT traversal in online games and Discord voice.
- **Real-time Speed Sparkline** on Windows streaming live throughput directly from the local authenticated telemetry endpoint.
