# DPI Bypass & Live Presets

> **[← Home](Home.md)** • **[🇹🇷 Türkçe DPI & Ön Ayarlar](DPI-SplitWire-ve-Performans-TR.md#canlı-dpi-ön-ayarları)**

FCarriers integrates a modified **ByeDPI (`ciadpi`)** native engine right inside the Android host app. Because DPI desynchronization runs directly on your phone's outgoing sockets, **every connected device** (Windows PC, iPhone, Mac, Console, Smart TV) automatically benefits without extra VPNs or third-party servers.

---

## Quick Presets (Android Home Screen)

| Preset | Engine Behavior | Recommended When |
| --- | --- | --- |
| **Default** *(Normal / Bypass Off)* | Direct mobile forwarding (`ciadpi` without desync flags). | No websites/apps are blocked on your carrier; lowest overhead. |
| **Default + DPI Bypass** *(OOB Split)* | Enables `--oob 1` (Out-Of-Band TCP segmentation). | Broadly tested and effective against common SNI/DPI blocks. |
| **Smart Auto-Bypass** *(Recommended)* | `--auto torst,redirect,ssl_err --oob 1` — Connects directly first and activates OOB **only** when a connection gets reset (`RST`), redirected, or suffers an SSL error. | Best all-around choice: zero side effects on unblocked sites, instant bypass on blocked ones. |
| **Custom** | Lets you pick any of the 16 built-in methods or type **Custom ByeDPI CLI flags**. | Specific carriers that require alternative desync flags (e.g., TLS record splitting or Disorder). |

---

## Live Hot-Swap (Change Presets Without Disconnecting!)

In FCarriers v3.0.0, **you do NOT need to stop sharing or disconnect your PC** to test or switch DPI presets:

1. While sharing is active on your Android phone, pick a different preset from the Home screen dropdown (or adjust the strategy in Settings).
2. Tap **Apply live (no disconnect)**.
3. FCarriers hot-swaps **only** the `ByeDpiProxy` engine in ~100 ms while keeping your **Wi-Fi Direct group**, **USB Direct RNDIS link**, **USB ADB tunnel**, and **HTTP/PAC bridge** completely alive.
4. Refresh the page or reconnect your app on the PC immediately!

---

## Carrier Strategy Tester (Benchmark on Your Own Carrier)

Different mobile carriers use different DPI equipment. Instead of guessing which method works best on your SIM:

1. Switch to **Advanced Mode** on Android (top-right button) and make sure sharing is stopped.
2. On the Home screen, tap **Test DPI strategies on my carrier**.
3. Enter any HTTPS domain (default quick picks include `discord.com` and other common targets) and tap **Start test**.
4. FCarriers binds temporary probes directly to your **mobile data** and benchmarks built-in methods, reporting pass/fail and latency (`ms`) for each.
5. Tap **Apply recommended** to save the fastest working strategy immediately.

---

## All 16 Built-In ByeDPI Strategies

Available in **Android Settings → Advanced DPI tuning → Bypass method**:

| # | Name | Underlying Flags |
| --- | --- | --- |
| 0 | Disorder | `--disorder 1` |
| 1 | Split | `--split 1` |
| 2 | Direct (Off) | *(none)* |
| 3 | Disorder + TLS split | `--disorder 1 --tlsrec 1+s` |
| 4 | Split + TLS split | `--split 1 --tlsrec 1+s` |
| 5 | SNI split | `--split 2+s` |
| 6 | SNI disorder | `--disorder 2+s` |
| 7 | Fake packet (TTL 3) | `--fake -1 --ttl 3` |
| 8 | OOB split *(tested)* | `--oob 1` |
| 9 | Reverse OOB split | `--disoob 1` |
| 10 | Fake packet (TTL 8) | `--fake -1 --ttl 8` |
| 11 | TLS record split | `--tlsrec 1+s` |
| 12 | Multiple splits | `--split 1 --split 2+s` |
| 13 | **Smart Auto OOB** | `--auto torst,redirect,ssl_err --oob 1` |
| 14 | OOB + UDP fake *(experimental voice/QUIC)* | `--oob 1 --udp-fake 3` |
| 15 | **Custom ByeDPI CLI flags** | User-supplied flags (validated) |

### Custom CLI Flags Safety Rules
When using **#15 Custom ByeDPI CLI flags**:
- Start with a flag (`-` or `--`), e.g. `--auto torst,ssl_err --oob 1 --tlsrec 1+s`.
- Maximum length: 256 characters, no control characters.
- To prevent breaking the local proxy socket, FCarriers automatically rejects `--ip` (`-i`), `--port` (`-p`), `--protect-path` (`-P`), `--help` (`-h`), and `--version` (`-v`).
