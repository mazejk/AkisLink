; FCarriers Native Windows Installer (Inno Setup 6)
; Compile with: iscc /DAppVersion=3.2.0 /DSourceDir=... /DOutputDir=... packaging\AkisLink.iss

#ifndef AppVersion
  #define AppVersion "3.2.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\releases\stage"
#endif
#ifndef OutputDir
  #define OutputDir "..\releases"
#endif

[Setup]
AppId={{8D7C4E91-9A36-4E53-9F7B-74C4C5C1D2E9}
AppName=FCarriers
AppVersion={#AppVersion}
AppPublisher=mazejk
AppPublisherURL=https://github.com/mazejk/FCarriers
AppSupportURL=https://github.com/mazejk/FCarriers/issues
DefaultDirName={autopf}\FCarriers
DefaultGroupName=FCarriers
AllowNoIcons=yes
LicenseFile={#SourceDir}\licenses\FCarriers-GPL-3.0.txt
OutputDir={#OutputDir}
OutputBaseFilename=FCarriers-{#AppVersion}-setup-x64
SetupIconFile={#SourceDir}\assets\akislink.ico
UninstallDisplayIcon={app}\FCarriers.exe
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
english.TaskAutoStart=Start FCarriers minimized in the system tray when Windows starts
turkish.TaskAutoStart=Windows açıldığında FCarriers'i sistem tepsisinde başlat
english.StatusInstallService=Installing FCarriers Background Routing Service...
turkish.StatusInstallService=FCarriers Arka Plan Yönlendirme Hizmeti kuruluyor...

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "installservice"; Description: "{cm:TaskInstallService}"; GroupDescription: "{cm:GroupNetworking}"
Name: "autostart"; Description: "{cm:TaskAutoStart}"; GroupDescription: "{cm:GroupNetworking}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\FCarriers"; Filename: "{app}\FCarriers.exe"
Name: "{group}\{cm:UninstallProgram,FCarriers}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\FCarriers"; Filename: "{app}\FCarriers.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "FCarriers"; ValueData: """{app}\FCarriers.exe"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "AkisLink"; Flags: deletevalue

[Run]
Filename: "{app}\FCarriers.Service.exe"; Parameters: "--install-service"; Flags: runhidden waituntilterminated; Tasks: installservice; StatusMsg: "{cm:StatusInstallService}"
Filename: "{app}\FCarriers.exe"; Description: "{cm:LaunchProgram,FCarriers}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\FCarriers.Service.exe"; Parameters: "--uninstall-service"; Flags: runhidden waituntilterminated; RunOnceId: "FCarriersUninstallService"

[Code]
procedure StopFCarriersGracefully(const AppDir: String);
var
  ResultCode: Integer;
  ServiceExe: String;
  LegacyServiceExe: String;
begin
  ServiceExe := AddBackslash(AppDir) + 'FCarriers.Service.exe';
  LegacyServiceExe := AddBackslash(AppDir) + 'AkisLink.Service.exe';
  if FileExists(ServiceExe) then
  begin
    Exec(ServiceExe, '--stop-all', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end
  else if FileExists(LegacyServiceExe) then
  begin
    Exec(LegacyServiceExe, '--stop-all', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end
  else
  begin
    Exec(ExpandConstant('{sys}\sc.exe'), 'stop FCarriersService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ExpandConstant('{sys}\sc.exe'), 'stop AkisLinkService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(2000);
  end;
  { Ask FCarriers / legacy AkisLink UI to close cleanly first, then force-close only app processes if still locked }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM FCarriers.exe /IM AkisLink.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM FCarriers.exe /IM FCarriers.Service.exe /IM AkisLink.exe /IM AkisLink.Service.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(300);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  ServiceExe: String;
begin
  StopFCarriersGracefully(ExpandConstant('{app}'));
  if not WizardIsTaskSelected('installservice') then
  begin
    ServiceExe := ExpandConstant('{app}\FCarriers.Service.exe');
    if FileExists(ServiceExe) then
      Exec(ServiceExe, '--uninstall-service', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ExpandConstant('{sys}\sc.exe'), 'delete AkisLinkService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopFCarriersGracefully(ExpandConstant('{app}'));
  Result := True;
end;
