# Profiles, Automation & Updates

> **[← Home](Home.md)** • **[🇹🇷 Türkçe Profiller & Otomasyon](DPI-SplitWire-ve-Performans-TR.md#profiller-otomasyon-ve-güncellemeler)**

---

## Simple Mode vs Advanced Mode & Setup Wizard

Both the Windows and Android apps include a **First-Run Setup Wizard** and two interface modes:

- **Simple Mode** *(Default)*: Calm, decluttered interface with everyday language — hides technical tuning panels (DNS/DoH, MTU, TUN Stack, SplitWire lists, Tasker switches, Custom CLI) so connecting is effortless.
- **Advanced Mode**: Unlocks every network, DPI, SplitWire, upstream, safety-guard, and diagnostic control.

**How to switch or re-run the wizard:**
- Click/tap the **Mode: Simple / Advanced** pill in the top header bar anytime (changes apply instantly without losing drafts).
- Go to **Settings → Experience Mode & Setup Wizard → Run setup wizard again** to step through the wizard anytime.

---

## Named Profiles & JSON Import / Export

Save distinct setups for different situations — for example **Home**, **Gaming USB**, **School (No Admin)**, or **Hotel Wi-Fi Repeater** — and switch in one click:

### On Windows (**Settings → Profiles & Backup**)
- **Save current…** — Saves your active settings under a custom name (up to 20 profiles).
- **Load / Delete** — Pick a profile from the dropdown and apply or remove it.
- **Export JSON… / Import JSON…** — Saves or restores a `.json` file containing both your current settings and all saved profiles. Great for moving to a new PC or sharing a tuned setup.

### On Android (**Settings → Profiles & Backup**)
- **Save profile… / Load profile / Delete profile** — Store up to 15 named presets (including transport mode, band, upstream, DPI strategy, and safety guards).
- **Export JSON** — Copies a clean JSON backup to your clipboard. **Wi-Fi passwords are excluded by default** so exports are safe to share.
- **Import JSON…** — Paste any exported FCarriers Android JSON to restore instantly.

---

## Per-Section Resets & Confirmed Factory Reset

- **Per-Section "Reset to defaults":** Located directly under **Appearance & Behavior**, **Routing Mode**, **Data Limit**, and **Network / Hotspot** headings so you can undo tweaks in one section without losing the rest of your setup.
- **Scroll-Safe Dropdowns (Windows):** Scrolling down the Settings page with your mouse wheel never accidentally changes closed dropdown (`ComboBox`) selections.
- **Reset Everything (Factory Reset):** At the bottom of Settings on both Windows and Android. Always asks for explicit confirmation before restoring defaults, clearing saved profiles/history, stopping active sharing, and (on Android) generating a fresh 8-character Wi-Fi password.

---

## Safety Guards & Automation

### Windows Behavior & Guards
- **Start minimized with Windows** — Launches straight into the system tray at login (`--minimized`).
- **Auto-connect when phone is detected** — Automatically connects when your phone's Wi-Fi SSID or USB link appears (respects manual Disconnect so it won't fight you when you click Disconnect!).
- **Session data limit** (`1 / 2 / 5 / 10 / 20 GB`) — Warns or optionally auto-disconnects when reached.
- **Local Session History** — Tracks your past sessions, durations, and 7-day data usage completely locally (never uploaded).

### Android Guards & Shortcuts
- **Quick Settings Tile:** Pull down your Android notification shade → Edit tiles → add the **FCarriers** tile to start/stop sharing from anywhere.
- **Home Screen Dynamic Shortcuts:** Long-press the FCarriers app icon for 1-tap **Toggle sharing** or **Wi-Fi QR code**.
- **Low-battery auto-stop** (`15% / 20% / 25%` when unplugged) — Protects your phone battery during long wireless sessions.
- **Session data cap auto-stop** (`1 / 2 / 5 / 10 GB`).
- **Idle auto-stop** (`15 / 30 / 60 min`) — Automatically stops Wi-Fi sharing when zero devices remain connected.

### Tasker / MacroDroid / ADB Automation (Android — Opt-In)
Disabled by default (`allowAutomation = false`). Enable under **Android Settings (Advanced) → Allow Tasker / MacroDroid automation intents**.

| Broadcast Action | Effect | Optional Extras |
| --- | --- | --- |
| `io.github.dovecoteescapee.byedpi.ACTION_START` | Starts sharing with saved config | `usb` (boolean), `usb_rndis` (boolean) |
| `io.github.dovecoteescapee.byedpi.ACTION_STOP` | Stops sharing cleanly | *(none)* |
| `io.github.dovecoteescapee.byedpi.ACTION_TOGGLE` | Toggles sharing on/off | `usb` (boolean), `usb_rndis` (boolean) |

Example via ADB shell (once enabled in Settings):
```bash
adb shell am broadcast -a io.github.dovecoteescapee.byedpi.ACTION_START -p app.akislink.hotspot
```

---

## 1-Click Updates

- **Windows:** Go to **Settings → Data Limit & Updates → Check for updates**. FCarriers queries GitHub Releases directly (verifying downloads come exclusively from `https://github.com/mazejk/FCarriers/releases/download/`). When a newer version is available, click **Download & install update** — FCarriers downloads the installer with live progress, stops the running app/service cleanly, upgrades in place, and relaunches automatically!
- **Android:** Open **Help → Check for updates (GitHub Releases)** to jump straight to the latest APK on GitHub.
