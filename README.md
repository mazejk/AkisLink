# AkisLink

Rootless phone-to-PC (and multi-device) mobile internet sharing over **Wi-Fi Direct** or **USB cable**, with optional **ByeDPI** DPI bypass. No remote VPN server is used.

- **Android host app** (`Android 10+`, ARM64, 16 KB page-aligned): forwards TCP + UDP over **Mobile Data**, **Wi-Fi Repeater**, or an **Active Phone VPN** across **Wi-Fi Hotspot**, **USB Direct (No ADB / RNDIS — fastest)**, or **USB ADB (zero-alloc UoT v2)**. Exposes **SOCKS5 (`:1080`)** with 512 KB UDP buffers and an **HTTP/HTTPS + Auto-Proxy (`proxy.pac`) + Setup Portal + Apple `.mobileconfig` server (`:8080`)** for zero-app sharing to iPhone, iPad, Mac, Linux, PlayStation, Xbox, Nintendo Switch, and Smart TVs. Includes Quick Settings tile, Wi-Fi QR pairing, Smart Auto-Bypass, in-app carrier strategy tester, connected device names, low-battery/data-cap/idle auto-stop guards, dynamic app shortcuts, and opt-in Tasker/MacroDroid automation.
- **Native Windows desktop app** (`.NET 10` compiled C# WPF + optional Background Service, plus legacy PowerShell build): supports **Full Device TUN mode** (`endpoint_independent_nat`, DNS caching, selectable Mixed/gVisor/System stack, optional Background Service for zero UAC prompts) and **System Proxy mode (zero Administrator rights needed)** for locked work/school PCs. Includes **Wi-Fi Hotspot** (with 1-click **Join Wi-Fi**), **USB Direct (No ADB)** auto-detection, **USB ADB**, **SplitWire Include-Only Dual-Network mode** with a visual running-apps picker + Discord/Browsers/Gaming presets, **Block Ads & Telemetry**, Auto-Connect, Start with Windows, live speed sparkline, Data Saver, **Network Doctor** (3x HTTPS latency + jitter + RFC 5389 STUN UDP check), local session history, and an Inno Setup 6 installer.

**Latest published preview release:** [AkisLink 2.0.0-preview.2](https://github.com/mazejk/AkisLink/releases/tag/v2.0.0-preview.2) *(this branch prepares `2.0.0-preview.3`)*

## Downloads (2.0.0-preview.2)

- [Android APK](https://github.com/mazejk/AkisLink/releases/download/v2.0.0-preview.2/AkisLink-2.0.0-preview.2.apk) — Android 10+, ARM64. Separately signed release package: `app.akislink.hotspot.release`.
- [Windows EXE](https://github.com/mazejk/AkisLink/releases/download/v2.0.0-preview.2/AkisLink-2.0.0-preview.2-windows-x64.exe) — Windows 10/11 x64. Client and engine included.
- [Complete release bundle](https://github.com/mazejk/AkisLink/releases/download/v2.0.0-preview.2/AkisLink-2.0.0-preview.2.zip) — binaries, corresponding source, notices, guides and SHA-256 checksums.

![AkisLink desktop](https://github.com/mazejk/AkisLink/releases/download/v2.0.0-preview.2/desktop-preview.png)

## Getting connected

1. Disconnect any old desktop client and stop PdaNet/other phone sharing.
2. Enable mobile data (or choose **Wi-Fi Repeater** / **Share active phone VPN** in Settings), open AkisLink on the phone, pick **Wi-Fi Hotspot** or **USB Cable**, and start sharing.
3. For Wi-Fi: join the displayed Wi-Fi network on Windows (or scan the QR code on another device). For USB: plug in a USB cable with USB debugging enabled.
4. Open AkisLink on Windows, click **Connect** (install the optional Background Service once in Settings for no-UAC clicks, or switch to **System Proxy Only** on locked PCs without admin rights).
5. Click **Check internet** to verify connectivity and latency.

**Other devices without installing an app** (iPhone, Mac, PlayStation, Xbox, Nintendo Switch, Smart TVs): join the phone's Wi-Fi network and enter `http://192.168.49.1:8080/proxy.pac` (Auto-Proxy) or `192.168.49.1:8080` (HTTP proxy) in Wi-Fi proxy settings.

**Presets:** **Default** keeps DPI bypass off. **Default + DPI Bypass** enables the tested OOB method. **Smart Auto-Bypass** connects directly first and enables OOB automatically on blocked connections. Use the in-app **Test DPI strategies** tool on your phone to benchmark which method works best on your carrier. Both apps support English and Türkçe with Light/Dark/System themes.

## Türkçe

AkisLink, root gerektirmeden **Wi-Fi Direct** veya **USB kablo** üzerinden telefonunuzun mobil internetini (veya otel/yurt Wi-Fi'ını ya da telefondaki aktif VPN'i) bilgisayarınıza ve diğer cihazlara iletir. İsteğe bağlı ByeDPI engel aşma içerir; uzak VPN sunucusu kullanmaz.

- **Windows:** Tam Cihaz TUN modu (tüm uygulamalar, oyunlar, ses; isteğe bağlı Arka Plan Hizmeti ile yönetici istemi olmadan) veya **Sistem Proxy Modu (Yönetici izni gerekmez)**. Otomatik bağlanma, Windows ile başlatma, canlı hız grafiği, Veri Tasarrufu, uygulama bazlı bölünmüş tünel ve oturum geçmişi içerir.
- **Diğer cihazlar (uygulama kurmadan):** iPhone, iPad, Mac, PlayStation, Xbox, Nintendo Switch ve Akıllı TV'ler telefonun Wi-Fi ağına bağlanıp `http://192.168.49.1:8080/proxy.pac` veya `192.168.49.1:8080` HTTP proxy adresini kullanabilir.

## Preview status

On the `dev/v2.0.0` development branch, the compiled `.NET 10` Windows app, service, C# test suite (13/13), native & legacy UI smoke tests, and PowerShell scripts pass locally. Android Gradle/NDK builds, `sing-box check`, and full real-device testing (carrier accounting, sustained/screen-off stability, games/voice, campus Wi-Fi, USB Direct/ADB, and IPv6) still require CI and hardware verification before tagging `2.0.0-preview.3`.

The release APK uses a persistent release signing key. The Windows executable has no Authenticode publisher signature.

## Source and notices

See [BUILDING.md](BUILDING.md) to build the Android APK, native `.NET 10` Windows bundle/installer, or legacy PowerShell bundle from source.

AkisLink derives from [ByeDPIAndroid](https://github.com/dovecoteescapee/ByeDPIAndroid) (GPL-3.0), incorporates modified [ByeDPI](https://github.com/hufrea/byedpi) native code (MIT), and packages official [sing-box](https://github.com/SagerNet/sing-box) 1.14.2 (GPL-3.0-or-later). Preserve the included notices/licenses and corresponding source when redistributing. No PdaNet code or branding is distributed.
