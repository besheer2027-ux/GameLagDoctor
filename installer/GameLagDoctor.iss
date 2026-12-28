; Inno Setup script for GameLagDoctor.
;
; Build the payload first:  pwsh -File build-release.ps1
; Then compile this script, pointing Payload at the published win-x64 folder:
;   iscc /DPayload="artifacts\GameLagDoctor-<version>-<stamp>\publish-win-x64" installer\GameLagDoctor.iss
;
; A per-user install is the default (no elevation, no UAC prompt). The optional
; machine-wide install is chosen with the standard Inno privilege dialog, which
; is why PrivilegesRequiredOverridesAllowed is set below.
;
; No runtime is downloaded: the payload is the self-contained publish, so setup
; works on a machine with no .NET installed and needs no internet connection.

#ifndef Payload
  #define Payload "artifacts\publish-win-x64"
#endif
#ifndef AppVersion
  #define AppVersion "1.9.1"
#endif

[Setup]
AppId={{7C1F3B42-9E4A-4C7B-9F1E-6A2D5C8B1043}
AppName=GameLagDoctor
AppVersion={#AppVersion}
AppPublisher=bisho_cs
AppPublisherURL=https://github.com/besheer2027-ux/GameLagDoctor
AppSupportURL=https://github.com/besheer2027-ux/GameLagDoctor/issues
AppUpdatesURL=https://github.com/besheer2027-ux/GameLagDoctor/releases
DefaultDirName={autopf}\GameLagDoctor
DefaultGroupName=GameLagDoctor
DisableProgramGroupPage=yes
OutputBaseFilename=GameLagDoctor-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Per-user by default; the user can choose a machine-wide install.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
MinVersion=10.0
UninstallDisplayIcon={app}\GameLagDoctor.exe
SetupIconFile=..\app.ico
LicenseFile=..\LICENSE
; The app writes only to the user's own AppData folder; leave it alone on uninstall
; except for the log folder, which is left in place on purpose so a crash can still
; be read after the app is gone.

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\GameLagDoctor"; Filename: "{app}\GameLagDoctor.exe"
Name: "{autodesktop}\GameLagDoctor"; Filename: "{app}\GameLagDoctor.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startwithwindows"; Description: "Start GameLagDoctor in the background with Windows"; GroupDescription: "Startup:"; Flags: unchecked

[Registry]
; The same single per-user value the app's own checkbox writes, created only if
; the task was ticked, and removed on uninstall either way.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "GameLagDoctor"; ValueData: """{app}\GameLagDoctor.exe"" --background"; Tasks: startwithwindows; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "GameLagDoctor"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\GameLagDoctor.exe"; Description: "{cm:LaunchProgram,GameLagDoctor}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Everything the app can have applied is put back before the files are removed:
; the journal holds the power plan, CPU priority, GPU preference, network values
; and any paused service, and this restores all of it.
Filename: "{app}\GameLagDoctor.exe"; Parameters: "--restore-all"; Flags: runhidden waituntilterminated; RunOnceId: "RestoreAll"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\tools"
