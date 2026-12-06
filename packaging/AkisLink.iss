; AkisLink Native Windows Installer (Inno Setup 6)
; Compile with: iscc /DAppVersion=2.0.0-preview.3 /DSourceDir=... /DOutputDir=... packaging\AkisLink.iss

#ifndef AppVersion
  #define AppVersion "2.0.0-preview.3"
#endif
#ifndef SourceDir
  #define SourceDir "..\releases\stage"
#endif
#ifndef OutputDir
  #define OutputDir "..\releases"
#endif

[Setup]
AppId={{8D7C4E91-9A36-4E53-9F7B-74C4C5C1D2E9}
AppName=AkisLink
AppVersion={#AppVersion}
AppPublisher=AkisLink Contributors
AppPublisherURL=https://github.com/mazejk/AkisLink
AppSupportURL=https://github.com/mazejk/AkisLink/issues
DefaultDirName={autopf}\AkisLink
DefaultGroupName=AkisLink
AllowNoIcons=yes
LicenseFile={#SourceDir}\licenses\AkisLink-GPL-3.0.txt
OutputDir={#OutputDir}
OutputBaseFilename=AkisLink-{#AppVersion}-setup-x64
SetupIconFile={#SourceDir}\assets\akislink.ico
UninstallDisplayIcon={app}\AkisLink.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "installservice"; Description: "Install Background Routing Service (no administrator prompts when connecting)"; GroupDescription: "Networking & Startup:"
Name: "autostart"; Description: "Start AkisLink minimized in the system tray when Windows starts"; GroupDescription: "Networking & Startup:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\AkisLink"; Filename: "{app}\AkisLink.exe"
Name: "{group}\{cm:UninstallProgram,AkisLink}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\AkisLink"; Filename: "{app}\AkisLink.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AkisLink"; ValueData: """{app}\AkisLink.exe"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\AkisLink.Service.exe"; Parameters: "--install-service"; Flags: runhidden waituntilterminated; Tasks: installservice; StatusMsg: "Installing AkisLink Background Routing Service..."
Filename: "{app}\AkisLink.exe"; Description: "{cm:LaunchProgram,AkisLink}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\AkisLink.Service.exe"; Parameters: "--uninstall-service"; Flags: runhidden waituntilterminated; RunOnceId: "AkisLinkUninstallService"
