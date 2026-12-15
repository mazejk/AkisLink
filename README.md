# FCarriers

**Author:** [mazejk](https://github.com/mazejk) *(formerly AkisLink)* • **Latest Release:** [FCarriers](https://github.com/mazejk/FCarriers/releases/latest) • **Wiki:** [English](wiki/Home.md) / [Türkçe](wiki/Ana-Sayfa-TR.md) ([GitHub Wiki](https://github.com/mazejk/FCarriers/wiki))

Rootless phone-to-PC (and multi-device) mobile internet sharing over **Wi-Fi Direct**, **USB Direct (No ADB)**, or **USB ADB**, with built-in **Ad & Tracker Blocker** and live-switchable **ByeDPI** DPI bypass. No remote VPN server is used.

- **Android host app** (`Android 10+`, ARM64, 16 KB page-aligned, signed release APK): forwards TCP + UDP over **Mobile Data**, **Wi-Fi Repeater**, or an **Active Phone VPN** across **Wi-Fi Hotspot (`DIRECT-FC-FCarriers`)**, **USB Direct (No ADB / RNDIS — fastest)**, or **USB ADB (zero-alloc UoT v2)**. Exposes **SOCKS5 (`:1080`)** with 512 KB UDP buffers and an **HTTP/HTTPS + Auto-Proxy (`proxy.pac`) + Setup Portal + Apple `.mobileconfig` server (`:8080`)** for zero-app sharing to iPhone, iPad, Mac, Linux, PlayStation, Xbox, Nintendo Switch, and Smart TVs. Includes a **live Ad & Tracker Blocker** (blocking 100+ ad/tracker/telemetry networks across both `:8080` and `:1080` with a live blocked-ads counter), **live DPI preset hot-swap** (no disconnect), 8-character readable Wi-Fi passwords, **Connection Stability Boost**, First-Run Setup Wizard, Simple & Advanced Mode, named Profiles + JSON import/export, Quick Settings tile, Wi-Fi QR pairing, Smart Auto-Bypass, carrier strategy tester, connected device names, battery/data/idle auto-stop guards, dynamic app shortcuts, and opt-in Tasker/MacroDroid automation.
- **Native Windows desktop app** (`.NET 10` compiled C# WPF + optional Background Service): supports **Full Device TUN mode** (`endpoint_independent_nat`, DNS caching, selectable Mixed/gVisor/System stack, optional Background Service for zero UAC prompts) and **System Proxy mode (zero Administrator rights needed)** for locked work/school PCs. Includes First-Run Setup Wizard, **Simple & Advanced Mode**, **1-click Ad & Tracker Blocker** (AdGuard DoH DNS + 100+ ad/tracker/telemetry filter rules), **Automatic Phone Wi-Fi Connection** (1-click auto-join on Connect, one-time `Join Wi-Fi…`, hands-free Auto-Connect), event-driven Wi-Fi monitoring (zero 24/7 Windows Location icon), **USB Direct (No ADB)** auto-detection, **USB ADB**, **SplitWire Include-Only Dual-Network mode** with a visual running-apps picker + Discord/Browsers/Gaming presets, Start with Windows, live speed sparkline, Data Saver (OFF by default), **Network Doctor** (3x HTTPS latency + jitter + RFC 5389 STUN UDP check), local session history, named Profiles + JSON import/export, per-section resets, 1-click in-app updater, and an Inno Setup 6 installer.

## Downloads

Visit **[GitHub Releases](https://github.com/mazejk/FCarriers/releases/latest)** to download:

- **Windows 1-Click Installer (`FCarriers-*-setup-x64.exe`)** — Recommended. Self-contained (no `.NET` or separate `sing-box.exe` download needed). Optionally installs the Background Routing Service to eliminate repeated UAC prompts and migrates older AkisLink settings automatically.
- **Windows Portable ZIP (`FCarriers-*-windows-portable-x64.zip`)** — Extract and run `FCarriers.exe` directly with no installation.
- **Android APK (`FCarriers-*.apk`)** — Signed release build, Android 10+, ARM64, 16 KB page-aligned.
- **`SHA256SUMS.txt`** — Checksums for all release files.

## Getting connected

1. Stop any other active tethering/proxy client if running.
2. Enable mobile data (or choose **Wi-Fi Repeater** / **Share active phone VPN** in Settings), open **FCarriers** on your phone, complete the quick setup wizard, pick **Wi-Fi**, **USB Direct**, or **USB ADB**, and tap **Start**.
3. **Wi-Fi:** Click **Join Wi-Fi…** once to save your phone's password — after that, clicking **Connect** (or enabling **Auto-Connect**) automatically joins your phone's Wi-Fi network and starts routing.
   **USB Direct (No ADB, fastest):** Plug in USB, enable Android **USB Tethering**, and pick **USB Direct** on both phone and PC.
   **USB ADB:** Plug in USB with USB debugging enabled and pick **USB ADB**.
4. Open **FCarriers** on Windows and click **Connect** (install the optional Background Service once in Settings for no-UAC clicks, or switch to **System Proxy Only** on locked PCs without admin rights).
5. Click **Test internet / Network Doctor** to verify latency and UDP reachability.

**Other devices without installing an app** (iPhone, iPad, Mac, Linux, PlayStation, Xbox, Nintendo Switch, Smart TVs): join the phone's Wi-Fi network and open `http://192.168.49.1:8080/` in a browser, or enter `http://192.168.49.1:8080/proxy.pac` (Auto-Proxy) / `192.168.49.1:8080` (HTTP proxy) in Wi-Fi proxy settings.

**Live Presets & Ad Blocker:** **Default** keeps DPI bypass off. **Default + DPI Bypass** enables the tested OOB method. **Smart Auto-Bypass** connects directly first and enables OOB automatically on blocked connections. Presets and **Ad & Tracker Blocker** can be switched **live** on your phone without disconnecting your PC! Both apps default to **English** and support **Türkçe** with Light/Dark/System themes.

## Türkçe

**Geliştirici:** [mazejk](https://github.com/mazejk) *(eski adıyla AkisLink)*

FCarriers, root gerektirmeden **Wi-Fi Direct**, **USB Doğrudan (ADB'siz)** veya **USB ADB** üzerinden telefonunuzun mobil internetini (veya otel/yurt Wi-Fi'ını ya da telefondaki aktif VPN'i) bilgisayarınıza ve diğer cihazlara iletir. Yerleşik **Reklam ve İzleyici Engelleyici** ile bağlantıyı kesmeden canlı değiştirilebilen ByeDPI engel aşma içerir; uzak VPN sunucusu kullanmaz.

- **Windows:** İlk açılış kurulum sihirbazı, **Basit / Gelişmiş Mod**, tek tık **Reklam ve İzleyici Engelleyici**, Tam Cihaz TUN modu (isteğe bağlı Arka Plan Hizmeti ile yönetici istemi olmadan) veya **Sistem Proxy Modu (Yönetici izni gerekmez)**. Otomatik Wi-Fi katılımı, olay tabanlı Wi-Fi izleme (7/24 Konum simgesi olmadan), canlı hız grafiği, SplitWire uygulama seçici, profiller/JSON yedekleme ve tek tık uygulama içi güncelleyici içerir.
- **Diğer cihazlar (uygulama kurmadan):** iPhone, iPad, Mac, PlayStation, Xbox, Nintendo Switch ve Akıllı TV'ler telefonun Wi-Fi ağına bağlanıp `http://192.168.49.1:8080/` kurulum sayfasını veya `http://192.168.49.1:8080/proxy.pac` adresini kullanabilir.

## Source and notices

See [BUILDING.md](BUILDING.md) to build the Android APK or native `.NET 10` Windows installer/bundle from source.

The Windows installer is currently unsigned (Windows SmartScreen may display "More info → Run anyway").

AkisLink is authored by **mazejk**, derives from [ByeDPIAndroid](https://github.com/dovecoteescapee/ByeDPIAndroid) (GPL-3.0), incorporates modified [ByeDPI](https://github.com/hufrea/byedpi) native code (MIT), and packages official [sing-box](https://github.com/SagerNet/sing-box) 1.14.2 (GPL-3.0-or-later). Preserve the included notices/licenses and corresponding source when redistributing.
