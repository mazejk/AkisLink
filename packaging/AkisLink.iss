; AkisLink Native Windows Installer (Inno Setup 6)
; Compile with: iscc /DAppVersion=3.1.0 /DSourceDir=... /DOutputDir=... packaging\AkisLink.iss

#ifndef AppVersion
  #define AppVersion "3.1.0"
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
AppPublisher=mazejk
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

[CustomMessages]
english.GroupNetworking=Networking & Startup:
turkish.GroupNetworking=Ağ ve Başlangıç:
english.TaskInstallService=Install Background Routing Service (no administrator popups when connecting)
turkish.TaskInstallService=Arka Plan Yönlendirme Hizmetini kur (bağlanırken yönetici onayı çıkmaz)
english.TaskAutoStart=Start AkisLink minimized in the system tray when Windows starts
turkish.TaskAutoStart=Windows açıldığında AkisLink'i sistem tepsisinde başlat
english.StatusInstallService=Installing AkisLink Background Routing Service...
turkish.StatusInstallService=AkisLink Arka Plan Yönlendirme Hizmeti kuruluyor...

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "installservice"; Description: "{cm:TaskInstallService}"; GroupDescription: "{cm:GroupNetworking}"
Name: "autostart"; Description: "{cm:TaskAutoStart}"; GroupDescription: "{cm:GroupNetworking}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\AkisLink"; Filename: "{app}\AkisLink.exe"
Name: "{group}\{cm:UninstallProgram,AkisLink}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\AkisLink"; Filename: "{app}\AkisLink.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AkisLink"; ValueData: """{app}\AkisLink.exe"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\AkisLink.Service.exe"; Parameters: "--install-service"; Flags: runhidden waituntilterminated; Tasks: installservice; StatusMsg: "{cm:StatusInstallService}"
Filename: "{app}\AkisLink.exe"; Description: "{cm:LaunchProgram,AkisLink}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\AkisLink.Service.exe"; Parameters: "--uninstall-service"; Flags: runhidden waituntilterminated; RunOnceId: "AkisLinkUninstallService"

[Code]
procedure StopAkisLinkGracefully(const AppDir: String);
var
  ResultCode: Integer;
  ServiceExe: String;
begin
  ServiceExe := AddBackslash(AppDir) + 'AkisLink.Service.exe';
  if FileExists(ServiceExe) then
  begin
    { Gracefully stop AkisLinkService (waits for STOPPED) and ONLY AkisLink's own sing-box.exe }
    Exec(ServiceExe, '--stop-all', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end
  else
  begin
    Exec(ExpandConstant('{sys}\sc.exe'), 'stop AkisLinkService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(2000);
  end;
  { Ask AkisLink.exe to close cleanly first, then force-close only AkisLink processes if still locked }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM AkisLink.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM AkisLink.exe /IM AkisLink.Service.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(300);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  ServiceExe: String;
begin
  StopAkisLinkGracefully(ExpandConstant('{app}'));
  if not WizardIsTaskSelected('installservice') then
  begin
    ServiceExe := ExpandConstant('{app}\AkisLink.Service.exe');
    if FileExists(ServiceExe) then
      Exec(ServiceExe, '--uninstall-service', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopAkisLinkGracefully(ExpandConstant('{app}'));
  Result := True;
end;
