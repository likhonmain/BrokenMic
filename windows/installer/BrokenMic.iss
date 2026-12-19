; ============================================================================
; BrokenMic — Standard Windows x64 Setup Installer (Inno Setup 6)
; Produces a self-contained, LZMA2-compressed native Windows setup wizard
; supporting All-Users (Program Files) and Per-User installs, clean upgrades,
; Windows Restart Manager, and AppUserModelID shortcuts.
; ============================================================================

#ifndef MyAppVersion
  #define MyAppVersion "1.6.0"
#endif
#ifndef SourceDir
  #define SourceDir "stage\app"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\release"
#endif
#ifndef OutputBaseFilename
  #define OutputBaseFilename "BrokenMic-Windows-x64-Setup"
#endif

#define MyAppName "BrokenMic"
#define MyAppPublisher "Tanvir Ahamed Likhon"
#define MyAppURL "https://github.com/likhonmain/BrokenMic"
#define MyAppExeName "BrokenMic.exe"
#define MyAppUserModelId "TanvirLikhon.BrokenMic"

[Setup]
AppId={{6A1D8E45-7B3C-4F19-8E52-3C9A2D71B8F4}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
AppMutex=BrokenMic_SingleInstance_Mutex
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
SetupIconFile=..\BrokenMic.App\Assets\BrokenMic.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
MinVersion=10.0.19041
CloseApplications=yes
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no
ChangesAssociations=no
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "Start {#MyAppName} automatically with Windows (silently in tray)"; GroupDescription: "System Integration:"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Clean up legacy DIY setup uninstaller if upgrading over an earlier v1.5.0 preview install
Type: files; Name: "{app}\Uninstall-BrokenMic.exe"

[Icons]
Name: "{autoprograms}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "Zero-Touch Wireless Phone Microphone for Windows"; AppUserModelID: "{#MyAppUserModelId}"
Name: "{autoprograms}\{#MyAppName}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Comment: "Zero-Touch Wireless Phone Microphone for Windows"; AppUserModelID: "{#MyAppUserModelId}"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#MyAppName}"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "taskkill.exe"; Parameters: "/IM {#MyAppExeName} /F"; Flags: runhidden waituntilterminated; RunOnceId: "StopBrokenMic"

[UninstallDelete]
Type: files; Name: "{userprograms}\{#MyAppName}.lnk"

[Code]
procedure StopRunningBrokenMic();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#MyAppExeName} /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningBrokenMic();
  { Remove legacy DIY BrokenMic.Setup ARP entry so Windows Installed Apps does not show a duplicate }
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\BrokenMic');
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningBrokenMic();
  Result := True;
end;
