# FCarriers Wiki

> **[Türkçe Wiki Ana Sayfası →](Ana-Sayfa-TR.md)** • **Author:** [mazejk](https://github.com/mazejk) • **Latest Release:** [v3.2.0](https://github.com/mazejk/FCarriers/releases/latest) • **License:** GPL-3.0

**FCarriers** is a free, open-source, rootless internet-sharing suite for **Android** and **Windows** (plus zero-app sharing to **iPhone, iPad, Mac, Linux, PlayStation, Xbox, Nintendo Switch, and Smart TVs**). It shares your phone's **Mobile Data**, **Wi-Fi (Repeater)**, or **Active Phone VPN** directly over **Wi-Fi Direct**, **USB Direct (No ADB)**, or **USB ADB**, with optional **live-switchable ByeDPI** bypass. **No remote VPN server is ever used.**

---

## How FCarriers Works

```mermaid
flowchart LR
    subgraph PC["Windows PC / Other Devices"]
        A["PC Apps, Games & Voice"] --> B["FCarriers Desktop<br/>(TUN Adapter or System Proxy)"]
        O["iPhone / Mac / Console / TV<br/>(No App Needed)"]
    end

    subgraph Link["Local Link (Zero Cloud Servers)"]
        W["Wi-Fi Direct (192.168.49.1)<br/>USB Direct RNDIS (No ADB)<br/>USB Cable (ADB UoT v2)"]
    end

    subgraph Phone["Android Phone (Rootless)"]
        P1["SOCKS5 :1080<br/>(ByeDPI + 512 KB UDP)"]
        P2["HTTP / PAC / Portal :8080<br/>(Apple .mobileconfig)"]
        U["Phone Upstream<br/>Mobile Data / Wi-Fi / Active VPN"]
        P2 --> P1 --> U
    end

    B --> W --> P1
    O --> W --> P2
    U --> I(("Internet"))
```

### Why FCarriers?

| Capability | Details |
| --- | --- |
| **Rootless Android Host** | Android 10+ (ARM64, 16 KB page-aligned). No root, no unlocked bootloader, no cloud proxy. |
| **3 Local Transports** | **Wi-Fi Hotspot** (with 1-click Join Wi-Fi & QR), **USB Direct (No ADB — fastest)**, and **USB ADB (TCP + UDP UoT v2)**. |
| **3 Phone Upstreams** | Share **Mobile Data**, extend hotel/dorm Wi-Fi (**Wi-Fi Repeater**), or share an **Active Phone VPN** (WireGuard / WARP / OpenVPN). |
| **Zero-App Multi-Device** | Built-in `:8080` HTTP/HTTPS proxy, Auto-Proxy (`proxy.pac`), setup web portal, and 1-tap Apple `.mobileconfig` profile. |
| **Live DPI Bypass Hot-Swap** | Switch ByeDPI presets on your phone in ~100 ms **without disconnecting Wi-Fi or USB**. |
| **SplitWire Dual-Network Mode** | Route **only** selected PC apps (e.g., Discord, browsers) through your phone while keeping everything else on your home Wi-Fi/Ethernet. |
| **Beginner & Power-User Friendly** | First-Run Setup Wizard, calm **Simple Mode** vs full **Advanced Mode**, named Profiles + JSON import/export, and 1-click in-app updates. |
| **No-Admin Mode on Windows** | Optional Background Service eliminates repeated UAC prompts; **System Proxy Only** mode works on locked school/work PCs with zero admin rights. |

---

## Wiki Contents

### English Guides
1. **[Quick Start](Quick-Start.md)** — Download, install, run the Setup Wizard, and get online in 2 minutes.
2. **[Connection Modes & Upstreams](Connection-Modes.md)** — Wi-Fi Hotspot vs USB Direct (No ADB) vs USB ADB, TUN vs System Proxy, Wi-Fi Repeater, and Phone VPN sharing.
3. **[Other Devices (No App Needed)](Other-Devices.md)** — Connect iPhone, iPad, Mac, Linux, PlayStation, Xbox, Nintendo Switch, and Smart TVs.
4. **[DPI Bypass & Live Presets](DPI-Bypass-and-Presets.md)** — Presets, live hot-swap without disconnecting, Carrier Strategy Tester, and Custom CLI flags.
5. **[SplitWire & Performance Tuning](SplitWire-and-Performance.md)** — Include-Only dual-network routing, Gaming preset, MTU/TUN stacks, DNS/DoH, Ad Blocker, and Android Stability Boost.
6. **[Profiles, Automation & Updates](Profiles-Automation-and-Updates.md)** — Simple vs Advanced Mode, Setup Wizard, JSON profiles, safety guards, Tasker/MacroDroid, and the 1-click updater.
7. **[Troubleshooting & FAQ](Troubleshooting-and-FAQ.md)** — Every Windows & Android error code, Network Doctor, Xiaomi/Samsung battery fixes, `eduroam`/`GSBWIFI`, and privacy FAQ.
8. **[Building from Source](Building-from-Source.md)** — Compile Windows `.NET 10` app/service/installer and Android 16 KB aligned APK yourself.

### Türkçe Rehberler
- **[Ana Sayfa (Türkçe)](Ana-Sayfa-TR.md)**
- **[Hızlı Başlangıç](Hizli-Baslangic-TR.md)**
- **[Bağlantı Modları ve Diğer Cihazlar](Baglanti-Modlari-ve-Cihazlar-TR.md)**
- **[DPI Engel Aşma, SplitWire ve Performans](DPI-SplitWire-ve-Performans-TR.md)**
- **[Sorun Giderme ve Sık Sorulan Sorular](Sorun-Giderme-ve-SSS-TR.md)**
