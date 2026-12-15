# Building from Source

> **[← Home](Home.md)** • **Repository:** [github.com/mazejk/FCarriers](https://github.com/mazejk/FCarriers)

All FCarriers binaries can be built cleanly from source with zero hidden blobs. Version metadata (`version`, `versionCode`, `assemblyVersion`, and pinned `singBoxVersion` / `singBoxRevision`) lives centrally in [`version.json`](https://github.com/mazejk/FCarriers/blob/main/version.json).

---

## Repository Layout

| Path | Description |
| --- | --- |
| `windows-app/AkisLink.Core/` | Shared `.NET 10` library: settings, profiles, `sing-box` config builder, STUN Network Doctor, Win32 WLAN/USB RNDIS helpers, Windows System Proxy manager, telemetry, localization, updater. |
| `windows-app/AkisLink.Service/` | Windows Background Routing Service (`FCarriersService`) + Named Pipe RPC server + `sing-box` supervisor. |
| `windows-app/AkisLink.Desktop/` | Compiled `.NET 10` WPF desktop app, Setup Wizard, Visual App Picker, Tray popup, and automated UI smoke test (`--smoke-test`). |
| `windows-app/AkisLink.Tests/` | Automated C# test suite (14 tests + live `sing-box check` validation). |
| `android/` | Rootless Android host app (Kotlin + native C/JNI modified ByeDPI engine with 16 KB ELF page alignment). |
| `packaging/` | `Build-WindowsNative.ps1`, Inno Setup 6 script (`AkisLink.iss`), Android release builder. |
| `.github/workflows/` | `ci.yml` (continuous build/test/lint) and `release.yml` (automated multi-platform releases + `SHA256SUMS.txt`). |

---

## Building Windows (`.NET 10` Native App & Installer)

### Prerequisites
- **Windows 10/11 x64**
- **[.NET 10 SDK](https://dotnet.microsoft.com/)** *(zero external NuGet dependencies required)*
- Optional: **[Inno Setup 6](https://jrsoftware.org/isinfo.php)** (for building `FCarriers-<version>-setup-x64.exe`)
- Official `sing-box` binary matching `version.json` placed in `windows/bin/sing-box.exe`

### Build & Run Tests
```powershell
dotnet build windows-app\AkisLink.sln -c Release

# Run all 14 unit tests (+ live sing-box config check if binary is present)
windows-app\AkisLink.Tests\bin\Release\net10.0-windows\AkisLink.Tests.exe --check-singbox windows\bin\sing-box.exe

# Run automated WPF UI smoke test
windows-app\AkisLink.Desktop\bin\Release\net10.0-windows\FCarriers.exe --smoke-test
```

### Package Self-Contained Installer & Portable ZIP
```powershell
packaging\Build-WindowsNative.ps1 -SelfContained -BuildInstaller -RequireSingBox
```
Outputs both `FCarriers-<version>-windows-portable-x64.zip` and `FCarriers-<version>-setup-x64.exe` into `releases/<version>/`.

---

## Building Android (16 KB Page-Aligned APK)

### Prerequisites
- **JDK 21** (`JAVA_HOME`)
- **Android SDK 34** (`compileSdk 34`, `build-tools;34.0.0`, `ANDROID_HOME`)
- **NDK `26.1.10909125`** and **CMake `3.22.1`**

The modified native ByeDPI source lives directly inside `android/app/src/main/cpp/` — no submodule fetch is needed.

### Debug Build, Lint & Unit Tests
```bash
./android/gradlew -p android assembleDebug lintDebug testDebugUnitTest --console=plain --no-daemon
```

### Signed Release Build
Provide a PKCS12 keystore via environment variables:
- `AKISLINK_SIGNING_STORE` — path to `.p12` keystore
- `AKISLINK_SIGNING_PASSWORD` — keystore password
- `AKISLINK_SIGNING_ALIAS` — key alias (default: `splitwire`)

```bash
./android/gradlew -p android assembleRelease lintRelease --console=plain --no-daemon
```

### Verify 16 KB ELF Page Alignment (Android 15+ Requirement)
```bash
unzip -p android/app/build/outputs/apk/debug/app-debug.apk lib/arm64-v8a/libbyedpi.so > /tmp/libbyedpi.so
readelf -lW /tmp/libbyedpi.so | awk '/LOAD/ { if ($NF != "0x4000") exit 1 }'
```

---

## Automated GitHub Releases

Pushing a version tag (e.g., `v3.0.0` for stable or `v3.1.0-preview.1` for pre-release) triggers `.github/workflows/release.yml`, which automatically:
1. Downloads the pinned official `sing-box` release, builds Windows, runs all 14 tests + `sing-box check` + WPF UI smoke test, and packages both the self-contained installer `.exe` and portable `.zip`.
2. Runs Android unit tests + lint, builds the 16 KB aligned APK, and checks `readelf` alignment.
3. Generates `SHA256SUMS.txt` and publishes the GitHub Release.

*(To sign CI release APKs with a persistent certificate so in-place Android upgrades never hit a signature conflict, configure `AKISLINK_SIGNING_STORE_BASE64`, `AKISLINK_SIGNING_PASSWORD`, and optional `AKISLINK_SIGNING_ALIAS` in GitHub Repository Secrets.)*

---

## License & Attribution

- **Author:** [mazejk](https://github.com/mazejk)
- **FCarriers:** Licensed under **GPL-3.0-or-later**.
- **Third-Party Components:**
  - Derived from [ByeDPIAndroid](https://github.com/dovecoteescapee/ByeDPIAndroid) (GPL-3.0)
  - Modified [ByeDPI](https://github.com/hufrea/byedpi) native engine (MIT)
  - Official [sing-box](https://github.com/SagerNet/sing-box) binary (GPL-3.0-or-later)
