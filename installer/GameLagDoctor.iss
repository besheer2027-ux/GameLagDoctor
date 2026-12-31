; Inno Setup script for GameLagDoctor.
;
; Build the payload first:  pwsh -File build-release.ps1
; Then compile this script. Paths in this file resolve against the script's own folder, so the
; default payload is ..\artifacts\publish-win-x64. Point it elsewhere with /DPayload if needed:
;   iscc /DPayload="..\artifacts\GameLagDoctor-<version>-<stamp>\publish-win-x64" installer\GameLagDoctor.iss
;
; A per-user install is the default (no elevation, no UAC prompt). The optional
; machine-wide install is chosen with the standard Inno privilege dialog, which
; is why PrivilegesRequiredOverridesAllowed is set below.
;
; No runtime is downloaded: the payload is the self-contained publish, so setup
; works on a machine with no .NET installed and needs no internet connection.

#ifndef Payload
  #define Payload "..\artifacts\publish-win-x64"
#endif
#ifndef AppVersion
  ; Read from the build being packaged rather than written here by hand. It was a hand-written number
  ; once, and it stayed at 1.9.1 while the app inside it was newer, so the setup program was labelled
  ; with a version it did not contain.
  #define AppVersion GetVersionNumbersString(Payload + "\GameLagDoctor.exe")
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
; The release script builds both payloads, so neither is refused here.
ArchitecturesAllowed=x86compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Machine-wide by default, in Program Files, because a per-user install would put an executable
; that runs elevated inside a folder the user can write to. A per-user install is still available
; from the privilege dialog, and setup shows where it will install.
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog commandline
MinVersion=10.0
UninstallDisplayIcon={app}\GameLagDoctor.exe
SetupIconFile=..\app.ico
; One copy at a time: setup will not install while the app runs, and the uninstaller asks it to
; close before anything is restored.
AppMutex=GameLagDoctor.SingleInstance
CloseApplications=force
RestartApplications=no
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
; Start with Windows is a per-user scheduled task with highest privileges, and creating one needs
; the elevation only the app has, so it is switched on in the app's own Background card instead of
; being half-created here.

[Run]
Filename: "{app}\GameLagDoctor.exe"; Description: "{cm:LaunchProgram,GameLagDoctor}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; The start-with-Windows task is created by the app's own card, so setup must remove it too, or
; uninstalling would leave an elevated logon task pointing at a deleted executable.
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""GameLagDoctor background"" /F"; Flags: runhidden waituntilterminated; RunOnceId: "DeleteStartupTask"
; And the value 1.9.x wrote under the Run key, which would raise a UAC prompt at every sign-in.
Filename: "{sys}\reg.exe"; Parameters: "delete ""HKCU\Software\Microsoft\Windows\CurrentVersion\Run"" /v GameLagDoctor /f"; Flags: runhidden waituntilterminated; RunOnceId: "DeleteOldRunValue"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\tools"

[Code]
// Everything the app can have applied is put back before the files are removed. The app requires
// administrator, so it is started elevated here and its exit code is checked: 0 means everything
// was put back, 1 means some settings could not be and stay in the journal, 2 means the restore
// could not run at all. A silent failure would leave his machine changed with nobody told.
procedure RestoreEverythingBeforeUninstall();
var
  ResultCode: Integer;
  Executable: String;
begin
  Executable := ExpandConstant('{app}\GameLagDoctor.exe');
  if not FileExists(Executable) then
    Exit;

  if not ShellExec('runas', Executable, '--restore-all', ExpandConstant('{app}'), SW_HIDE,
                   ewWaitUntilTerminated, ResultCode) then
  begin
    MsgBox('GameLagDoctor could not be started to put your Windows settings back. Open the app ' +
           'once and press Stop and restore before removing it.', mbError, MB_OK);
    Exit;
  end;

  if ResultCode = 1 then
    MsgBox('Some Windows settings could not be put back and are still recorded in the journal. ' +
           'Open GameLagDoctor once and press Stop and restore to finish.', mbError, MB_OK)
  else if ResultCode = 2 then
    MsgBox('The restore did not run. Open GameLagDoctor once and press Stop and restore before ' +
           'removing it.', mbError, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    RestoreEverythingBeforeUninstall();
end;
