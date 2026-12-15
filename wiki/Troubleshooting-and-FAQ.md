# Troubleshooting & FAQ

> **[← Home](Home.md)** • **[🇹🇷 Türkçe Sorun Giderme & SSS](Sorun-Giderme-ve-SSS-TR.md)**

---

## Using Network Doctor (Windows)

While connected, click **Test internet** (Simple Mode) or **Network Doctor** (Advanced Mode) on the main screen. Network Doctor runs:
1. **3x HTTPS latency & jitter probes** (average ms + jitter ms) through the active tunnel.
2. **RFC 5389 STUN UDP probe** to confirm that UDP traffic (Discord voice, online gaming, WebRTC) flows end-to-end.

If you need help or want to open a GitHub Issue, click **Diagnostics → Copy private-safe report** on Windows and **Help → Copy redacted diagnostics** on Android. Reports automatically exclude passwords, Wi-Fi names, and browsing history.

---

## Windows Error Codes

| Code | Cause | How to Fix |
| --- | --- | --- |
| `WIFI_TIMEOUT` | Windows did not join the phone's Wi-Fi network. | Start sharing on your phone first, then click **Join Wi-Fi…** in FCarriers or connect via Windows Wi-Fi settings. |
| `USB_RNDIS_MISSING` | No Android USB Tethering adapter found. | Use a data USB cable (not charge-only), enable **Android USB Tethering** in phone settings, tap **Start** in **USB Direct** mode on the phone, then retry. |
| `ADB_MISSING` | `adb.exe` not found (USB ADB mode). | Install Android `platform-tools` or set the `adb.exe` path under **Settings → Advanced** — or switch to **USB Direct (No ADB)** which needs no ADB at all! |
| `USB_NO_DEVICE` | Phone not authorized for ADB. | Enable **USB Debugging** in Android Developer Options, replug USB, tap **Allow** on the phone prompt. |
| `PHONE_UNREACHABLE` | PC cannot reach phone proxy (`:1080`). | Confirm FCarriers is actively **Sharing** on the phone and PC is joined to the phone's Wi-Fi / USB link. |
| `HTTP_PROXY_UNREACHABLE` | System Proxy mode cannot reach `:8080`. | Enable **HTTP/HTTPS & Auto-Proxy (:8080)** in Android Settings (on by default) and start sharing first. |
| `START_DENIED` | Windows UAC prompt was declined. | Allow the UAC prompt on Connect, **or** install the **Background Service** once in Settings (zero future UAC prompts), **or** switch to **System Proxy Only** mode. |
| `ENGINE_EXIT` | `sing-box` exited unexpectedly. | Click **Diagnostics → Open technical log** to see the exact line. If a previous crash left an orphan interface, FCarriers v3.0.0 automatically cleans up orphans and selects a free TUN name on retry. |
| `DATA_LIMIT` | Reached your configured session GB limit. | Normal guard behavior. Raise or turn off the limit under **Settings → Data Limit & Updates**. |

---

## Android Error Codes

| Code | Cause | How to Fix |
| --- | --- | --- |
| `WIFI_PERMISSION` | Nearby Wi-Fi / Location permission denied. | Open **Help → Open app permissions**, allow **Nearby devices** (Android 13+) or **Location** (Android 10–12). |
| `WIFI_OFF` / `WIFI_LOST` | Phone Wi-Fi turned off or Wi-Fi Direct dropped. | Turn phone Wi-Fi ON and disable aggressive power-saving modes. |
| `GROUP_CONFLICT` | Another Wi-Fi Direct sharing app owns the group. | Stop any other Wi-Fi Direct tethering app, toggle phone Wi-Fi off/on once, and restart FCarriers. |
| `MOBILE_UNAVAILABLE` / `MOBILE_LOST` | Cellular data is off or dropped past the 8s handoff grace window. | Check mobile data toggle, signal bars, and default data SIM. |
| `UPSTREAM_WIFI_UNAVAILABLE` | Wi-Fi Repeater mode chosen, but phone isn't connected to Wi-Fi. | Connect your phone to a Wi-Fi network first, or switch Upstream back to **Mobile Data**. |
| `UPSTREAM_VPN_UNAVAILABLE` | Share Active Phone VPN chosen, but no active default route found. | Connect your phone's VPN or enable mobile data first. |
| `USB_TETHER_OFF` / `USB_TETHER_LOST` | Android USB Tethering is off or cable unplugged. | Enable USB Tethering in Android Settings (use the shortcut button in FCarriers). |
| `BATTERY_LOW` / `DATA_LIMIT` / `IDLE_TIMEOUT` | Automatic safety guard triggered. | Plug in charger or adjust thresholds in Android **Settings** (Advanced Mode). |

---

## Phone Screen-Off Stability (Xiaomi / Samsung / Oppo / Huawei)

Android vendors aggressively kill background services when the screen locks. For rock-solid multi-hour sharing:
1. Open FCarriers on Android → **Help → Open battery optimization settings** → set **FCarriers** to **Unrestricted / Don't optimize**.
2. **Xiaomi (HyperOS / MIUI):** Also open *App info → Battery saver → No restrictions* and enable **Autostart**; lock FCarriers in the Recent Apps switcher (pull down / tap lock icon).
3. **Samsung (OneUI):** *Settings → Battery → Background usage limits → Never auto sleeping apps → add FCarriers*.
4. Keep **Connection Stability Boost** enabled in FCarriers Android Settings.

---

## Campus / Captive Portal Wi-Fi (`eduroam`, `GSBWIFI`, Hotel Wi-Fi)

- **Always disconnect FCarriers on Windows** before joining `eduroam` or `GSBWIFI` directly from your PC (Wi-Fi mode also auto-disconnects if Windows switches away from `DIRECT-FC-*`).
- Want to share a **hotel/dorm Wi-Fi** that limits you to 1 device? Sign into the captive portal on your phone first, then set FCarriers Android **Upstream** to **Wi-Fi Repeater** and connect your PC/console through your phone!

---

## Frequently Asked Questions (FAQ)

**Q: Does FCarriers send my traffic through any external server or collect my data?**
No. FCarriers has **zero remote servers**. Traffic travels directly from your PC to your phone over your local Wi-Fi/USB link, and straight out through your phone's own carrier/Wi-Fi connection. Session history and settings are stored strictly locally on your device.

**Q: Does FCarriers require root on Android?**
No. Everything runs 100% rootless on stock Android 10+.

**Q: Why does Windows SmartScreen warn when running the installer?**
Code-signing Authenticode certificates cost hundreds of dollars per year. FCarriers is a free, open-source project by **mazejk** built transparently on GitHub Actions from public source code. Verify SHA-256 hashes via `SHA256SUMS.txt` on the Releases page and click **More info → Run anyway**.

**Q: Android says *"App not installed as package conflicts with an existing package"* when updating the APK.**
This happens if you previously installed an APK signed with a different key (for example, an older development/debug build vs a newly signed build). Uninstall the old FCarriers Android app first (you can export your settings via **Settings → Export JSON** beforehand), then install the new APK.

**Q: Can I change DPI presets without kicking myself out of a Discord call or download?**
Yes! On Android, pick the new preset on the Home screen and tap **Apply live (no disconnect)**. Only the ByeDPI engine restarts (~100 ms) while Wi-Fi/USB stays connected.

**Q: Does this guarantee carrier hotspot quota bypass?**
No claim is made about carrier billing or hotspot accounting — carrier accounting varies widely by ISP and is unverified.
