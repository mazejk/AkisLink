# Building AkisLink

Version metadata (`version`, `versionCode`, `assemblyVersion`, and pinned `singBoxVersion` / `singBoxRevision`) is centralized in `version.json` at the repository root.

## Android

Android source includes the modified native ByeDPI engine (`android/app/src/main/cpp/`); no native submodule checkout is needed.

Requirements:
- JDK 21 (`JAVA_HOME`)
- Android SDK 34 / build-tools 34.0.0 (`ANDROID_HOME`)
- NDK 26.1.10909125 and CMake 3.22.1

Debug build, lint, and unit tests:
```powershell
android\gradlew.bat -p android assembleDebug lintDebug testDebugUnitTest --console=plain --no-daemon
```

On a Windows system using a non-ASCII workspace path, run JVM tests separately with `-Dorg.gradle.jvmargs="-Xmx2048m -Dfile.encoding=windows-1254"` (adapt to the native Windows code page). Keep ordinary native compilation in UTF-8.

Release build:
Set `SPLITWIRE_SIGNING_STORE` (or `AKISLINK_SIGNING_STORE`) and `SPLITWIRE_SIGNING_PASSWORD` (or `AKISLINK_SIGNING_PASSWORD`) for a PKCS12 keystore (default alias `splitwire`, overridable via `AKISLINK_SIGNING_ALIAS`), then run `assembleRelease lintRelease` or `packaging/Build-AndroidRelease.ps1`. Release builds enable R8 code and resource shrinking with JNI keep rules in `android/app/proguard-rules.pro` and 16 KB ELF page alignment in `CMakeLists.txt`.

## Windows (Native C# WPF + Background Service — Recommended)

Requires the .NET 10 SDK (zero external NuGet packages required).

Build, run C# unit tests, and run the compiled WPF smoke test:
```powershell
dotnet build windows-app\AkisLink.sln -c Release
windows-app\AkisLink.Tests\bin\Release\net10.0-windows\AkisLink.Tests.exe
windows-app\AkisLink.Desktop\bin\Release\net10.0-windows\AkisLink.exe --smoke-test
```

Package a native release ZIP (bundles `AkisLink.exe`, `AkisLink.Service.exe`, `bin/sing-box.exe`, and licenses):
```powershell
packaging\Build-WindowsNative.ps1
```

## Windows (Legacy PowerShell Launcher)

Place the official `sing-box` Windows x64 binary (version matching `version.json`) in `windows/bin/sing-box.exe` and its distribution `LICENSE` in `windows/bin/sing-box-<version>-windows-amd64/LICENSE`.

Use Windows .NET Framework 4.8 (`csc.exe`) and Windows PowerShell 5.1 to run:
```powershell
packaging\Build-WindowsRelease.ps1
```
This embeds the scripts, logo, engine, notices, and a SHA-256 manifest into a standalone launcher EXE.

Desktop UI regression test:
```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File windows\SplitWire.ps1 -SmokeTest
```
This uses isolated `smoke-settings.json`, exercises EN/TR buttons, draft preservation, IPv4/port/MTU/DoH validation, DNS/LAN/QUIC persistence, native WLAN queries, and connection/tray states without modifying system routes.

To validate generated `sing-box` configs without administrator privileges or route changes:
```powershell
windows\Connect-Hotspot.ps1 -CheckOnly -DnsPreset cloudflare -BypassLan -Mtu 1400
```

## Release Snapshot

To build a portable native Windows ZIP + optional Inno Setup 6 installer (`AkisLink-<version>-setup-x64.exe` with optional Background Service & Windows auto-start tasks):
```powershell
packaging\Build-WindowsNative.ps1 -SelfContained -BuildInstaller
```

After both binaries and the matching `sing-box` source archive are available, run `packaging/Save-ReleaseSnapshot.ps1` (pass `-VendorSourcePath` if the `sing-box` source ZIP is outside `releases/` or `.tools/`). Increment `version.json` before creating a new release; the script refuses to overwrite an existing `Source.zip`.
