; Built by scripts/Publish.ps1, which passes Version, NumericVersion, Architecture and Source (the published files).

#if Architecture == "arm64"
  #define Windows "arm64"
#else
  #define Windows Architecture + "os"
#endif

[Setup]
; Identifies earlier installations, so it must never change.
AppId={{6E0B5C52-7E0C-4F0B-9B1C-3D5A8F6B2E47}
AppName=Net-Vanguard
AppVersion={#Version}
AppPublisher=Aaron Fredrick
AppPublisherURL=https://github.com/aaron-fredrick/Net-Vanguard
AppSupportURL=https://github.com/aaron-fredrick/Net-Vanguard/issues
VersionInfoVersion={#NumericVersion}
MinVersion=10.0.19041
ArchitecturesAllowed={#Windows}
#if Architecture != "x86"
ArchitecturesInstallIn64BitMode={#Windows}
#endif
; Always Program Files: the app runs as administrator, so other programs must not be able to replace its files.
DefaultDirName={autopf}\Net-Vanguard
DisableDirPage=yes
DisableProgramGroupPage=yes
; The code below closes the app. Windows only asks it to close, and it would stay in the tray.
CloseApplications=no
SetupIconFile=..\NetVanguard.App\Assets\NetVanguard.ico
UninstallDisplayIcon={app}\app\NetVanguard.App.exe
UninstallDisplayName=Net-Vanguard
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[InstallDelete]
; Files that the new version no longer has.
Type: filesandordirs; Name: "{app}\app"
Type: filesandordirs; Name: "{app}\daemon"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Net-Vanguard"; Filename: "{app}\app\NetVanguard.App.exe"

[Run]
Filename: "{app}\app\NetVanguard.App.exe"; Description: "Open Net-Vanguard"; Flags: postinstall nowait skipifsilent runascurrentuser

[Code]
const
  ServiceMutex = 'Global\NetVanguard.Daemon';
  ServiceStopTimeout = 15000;
  StartupTask = '/TN "Net-Vanguard"';

function Run(const FileName, Parameters: String): Boolean;
var
  ExitCode: Integer;
begin
  Result := Exec(FileName, Parameters, '', SW_HIDE, ewWaitUntilTerminated, ExitCode) and (ExitCode = 0);
end;

procedure EndProgram(const FileName: String);
begin
  Run(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ' + FileName);
end;

function CloseNetVanguard: Boolean;
var
  Waited: Integer;
begin
  { Once the app is gone, the service saves its data and stops by itself. }
  EndProgram('NetVanguard.App.exe');
  Waited := 0;
  while CheckForMutexes(ServiceMutex) and (Waited < ServiceStopTimeout) do
  begin
    Sleep(250);
    Waited := Waited + 250;
  end;

  if CheckForMutexes(ServiceMutex) then EndProgram('NetVanguard.Daemon.exe');
  Sleep(500); { Windows releases the files of an ended program a moment later. }
  Result := not CheckForMutexes(ServiceMutex);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if not CloseNetVanguard then Result := 'Net-Vanguard is still running. Quit it from its icon in the system tray, then try again.';
end;

function RemoveStartupTask: Boolean;
var
  Schtasks: String;
begin
  Schtasks := ExpandConstant('{sys}\schtasks.exe');
  Result := not Run(Schtasks, '/Query ' + StartupTask) or Run(Schtasks, '/Delete /F ' + StartupTask);
end;

function UndoWindowsChanges: Boolean;
begin
  Result := CloseNetVanguard;
  Result := Run(ExpandConstant('{app}\daemon\NetVanguard.Daemon.exe'), '--clean-up') and Result;
  Result := RemoveStartupTask and Result;
end;

procedure OfferToDeleteData;
var
  Shared, Personal: String;
begin
  if UninstallSilent then Exit;
  if MsgBox('Also delete your traffic history, quotas, upload limits, settings and logs?' + #13#10#13#10 +
    'Choose No to keep them for a later installation.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES then Exit;

  Shared := ExpandConstant('{commonappdata}\NetVanguard');
  Personal := ExpandConstant('{localappdata}\NetVanguard');
  DelTree(Shared, True, True, True);
  DelTree(Personal, True, True, True);
  if DirExists(Shared) or DirExists(Personal) then
    MsgBox('Some files could not be deleted. You can delete these folders yourself:' + #13#10 + Shared + #13#10 + Personal, mbError, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usUninstall) and not UndoWindowsChanges then
  begin
    { Without the program, the user could only remove what is left by hand. }
    if UninstallSilent then Abort;
    if MsgBox('Some blocks, upload limits or the startup task could not be removed.' + #13#10#13#10 +
      'Uninstall anyway? What is left stays active until you remove it in Windows Firewall or Task Scheduler.',
      mbError, MB_YESNO or MB_DEFBUTTON2) <> IDYES then Abort;
  end;

  if CurUninstallStep = usPostUninstall then OfferToDeleteData;
end;
