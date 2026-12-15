# Quick Start Guide

> **[← Home](Home.md)** • **[🇹🇷 Türkçe Hızlı Başlangıç](Hizli-Baslangic-TR.md)**

Get connected with FCarriers in under 2 minutes.

---

## Requirements

| Platform | Minimum Requirement |
| --- | --- |
| **Android (Host)** | Android 10 (API 29) or newer, 64-bit ARM (`arm64-v8a`). No root required. |
| **Windows (Client)** | Windows 10 or Windows 11 (64-bit x64). Self-contained installer includes `.NET 10` and `sing-box` — **no extra installs needed**. |
| **Other Devices** | Any device with Wi-Fi + HTTP/PAC/SOCKS5 proxy settings (iPhone, iPad, Mac, Linux, PlayStation, Xbox, Switch, Smart TV). |

---

## Step 1: Download FCarriers

Download the latest release from **[GitHub Releases](https://github.com/mazejk/FCarriers/releases/latest)**:

- **Windows (Recommended):** `FCarriers-3.0.0-setup-x64.exe` — 1-click installer.
- **Windows (Portable, no install):** `FCarriers-3.0.0-windows-portable-x64.zip` — extract anywhere and run `FCarriers.exe`.
- **Android:** `FCarriers-3.0.0*.apk` — install on your phone.

> **Windows SmartScreen Note:** Because FCarriers is an independent open-source project without a paid Authenticode certificate, Windows SmartScreen may show *"Windows protected your PC"*. Click **More info → Run anyway**. You can verify file integrity against `SHA256SUMS.txt` on the release page.

---

## Step 2: Install & Set Up on Android

1. Install the `.apk` on your phone (allow *Install unknown apps* if prompted).
2. Open **FCarriers**. The **3-step Setup Wizard** opens automatically:
   - **Step 1:** Choose language (**English** default, or **Türkçe**) and theme (System / Dark).
   - **Step 2:** Choose **Simple Mode** *(Recommended — calm screen, everyday words)* or **Advanced Mode** *(all network, DPI, and automation controls)*.
   - **Step 3:** Choose your starting preset:
     - **Standard Wi-Fi sharing** (DPI bypass off)
     - **Smart Auto-Bypass** (direct first, automatically enables OOB only on blocked sites)
     - **USB Direct cable** (fastest, zero ADB needed)
3. **Important for Screen-Off Stability:** Open **Help → Open battery optimization settings** and set FCarriers to **Unrestricted / No restrictions**. Without this, Android manufacturers (especially Xiaomi HyperOS/MIUI and Samsung OneUI) may pause sharing when your screen turns off.
4. Tap **Start hotspot** (grant the *Nearby Wi-Fi* permission when asked).
5. Note your 8-character Wi-Fi password (tap **Copy current Wi-Fi password** or **Show Wi-Fi QR code**).

---

## Step 3: Install & Set Up on Windows

### Option A — 1-Click Installer (Recommended)
1. Run `FCarriers-3.0.0-setup-x64.exe`.
2. Keep **"Install Background Routing Service"** checked!
   - Why? This installs `FCarriersService` once so clicking **Connect** / **Disconnect** works **instantly with zero UAC administrator popups**.
3. Optionally check **"Start FCarriers minimized in the system tray when Windows starts"**.
4. Finish setup and let FCarriers launch.

### Option B — Portable ZIP (No Installation)
1. Extract `FCarriers-3.0.0-windows-portable-x64.zip` into a folder (e.g., `C:\Tools\FCarriers`).
2. Run `FCarriers.exe`.
3. In portable mode, clicking Connect prompts Windows UAC once per session — OR you can install the Background Service anytime under **Settings**, OR switch to **System Proxy Only** mode for zero admin prompts.

### First-Run Setup Wizard on Windows
1. Pick your **Language & Theme** (live preview).
2. Pick **Simple Mode** or **Advanced Mode** (you can toggle anytime via the top-right pill button).
3. Pick your **Usage Preset** (Daily Wi-Fi, USB Cable Fast, Gaming / Low-Latency, SplitWire Discord/Browser Only, or No-Admin System Proxy).
4. Click **Finish & Start**.

---

## Step 4: Connect & Verify

### Over Wi-Fi (Default)
1. Start sharing in FCarriers on your phone.
2. On Windows, click **Join Wi-Fi…** right inside FCarriers (enter the phone's 8-character password once) — or join the `DIRECT-FC-FCarriers` network from Windows Wi-Fi settings.
3. Click **Connect**.
4. Once the status dot turns green (**Connected**), click **Test internet** (or **Network Doctor** in Advanced Mode) to confirm HTTPS latency and UDP reachability.

### Over USB Cable (Fastest — Zero ADB!)
1. Plug your phone into your PC with a data-capable USB cable.
2. On your phone, enable **Android USB Tethering** (*Settings → Network & internet → Hotspot & tethering → USB tethering*, or tap the shortcut button inside FCarriers).
3. Select **USB Direct / USB Cable** on both your phone and Windows, tap **Start** on the phone, then click **Connect** on Windows.

---

## Next Steps
- Compare all transports & routing modes → **[Connection Modes & Upstreams](Connection-Modes.md)**
- Share to iPhone, Mac, PlayStation, Switch, or Smart TV → **[Other Devices](Other-Devices.md)**
- Bypass carrier/ISP blocks live without disconnecting → **[DPI Bypass & Live Presets](DPI-Bypass-and-Presets.md)**
