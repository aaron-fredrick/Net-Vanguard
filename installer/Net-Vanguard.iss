; Built by scripts/Publish.ps1, which passes Version, NumericVersion, Windows (the kind of Windows it is for)
; and Source (the published files).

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
ArchitecturesInstallIn64BitMode=x64os or arm64
; Always Program Files: the app runs as administrator, so other programs must not be able to replace its files.
DefaultDirName={autopf}\Net-Vanguard
DisableDirPage=yes
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE.md
SetupLogging=yes
; The code below closes the app. Windows only asks it to close, and it would stay in the tray.
CloseApplications=no
SetupIconFile=..\NetVanguard.App\Assets\NetVanguard.ico
UninstallDisplayIcon={app}\app\NetVanguard.App.exe
UninstallDisplayName=Net-Vanguard
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[InstallDelete]
; Files that the new version no longer has.
Type: filesandordirs; Name: "{app}\app"
Type: filesandordirs; Name: "{app}\daemon"

[Files]
; The marker would make the installed app keep its data in Program Files.
Source: "{#Source}\*"; DestDir: "{app}"; Excludes: "\portable.txt"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Net-Vanguard"; Filename: "{app}\app\NetVanguard.App.exe"
Name: "{autodesktop}\Net-Vanguard"; Filename: "{app}\app\NetVanguard.App.exe"; Tasks: desktopicon

[Registry]
; Read by DataFolder.cs. Not removed with the program: a later installation finds data that was kept.
Root: HKA; Subkey: "Software\Net-Vanguard"; ValueType: string; ValueName: "DataFolder"; ValueData: "{code:GetDataFolder}"; Check: IsOtherDataFolderChosen

[Run]
Filename: "{app}\app\NetVanguard.App.exe"; Description: "Open Net-Vanguard"; Flags: postinstall nowait skipifsilent runascurrentuser

[Code]
const
  ServiceMutex = 'Global\NetVanguard.Daemon';
  ServiceStopTimeout = 15000;
  StartupTask = '/TN "Net-Vanguard"';
  SettingsKey = 'Software\Net-Vanguard';
  FixedDrive = 3;
  SupportsPermissions = 8;

var
  DataPage: TInputDirWizardPage;
  IsFirstInstallation: Boolean;

function GetDriveType(RootPath: String): Cardinal; external 'GetDriveTypeW@kernel32.dll stdcall setuponly';
function GetVolumeInformation(RootPath, Name: String; NameSize: Cardinal; var SerialNumber, MaxNameLength, Features: Cardinal;
  FileSystem: String; FileSystemSize: Cardinal): Boolean; external 'GetVolumeInformationW@kernel32.dll stdcall setuponly';

function DefaultDataFolder: String;
begin
  Result := ExpandConstant('{commonappdata}\NetVanguard');
end;

procedure InitializeWizard;
var
  Folder: String;
begin
  { Data from an earlier installation stays where it is. The app can move it. }
  IsFirstInstallation := not RegValueExists(HKA, SettingsKey, 'DataFolder') and not DirExists(DefaultDataFolder + '\data');

  DataPage := CreateInputDirPage(wpLicense, 'Data Folder', 'Where should Net-Vanguard save its data?',
    'Your traffic history, quotas, upload limits and logs are saved in this folder. You can move them later in Settings.', False, 'NetVanguard');
  DataPage.Add('');
  Folder := ExpandConstant('{param:DATADIR}');
  if Folder = '' then Folder := DefaultDataFolder;
  DataPage.Values[0] := Folder;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = DataPage.ID) and not IsFirstInstallation;
end;

{ Always a folder of its own, so that nothing else in the chosen one is touched. }
function GetDataFolder(Param: String): String;
begin
  Result := RemoveBackslashUnlessRoot(Trim(DataPage.Values[0]));
  if CompareText(ExtractFileName(Result), 'NetVanguard') <> 0 then Result := AddBackslash(Result) + 'NetVanguard';
end;

function IsOtherDataFolderChosen: Boolean;
begin
  Result := IsFirstInstallation and (CompareText(GetDataFolder(''), DefaultDataFolder) <> 0);
end;

{ The same rules as in DataMove.cs. The app runs as administrator, which does not see the user's network drives,
  other drives can be unplugged, and without permissions every user of the PC could read the history. }
function FindDataFolderProblem: String;
var
  Folder, Drive: String;
  SerialNumber, MaxNameLength, Features: Cardinal;
begin
  if not IsFirstInstallation then Exit;

  Folder := GetDataFolder('');
  Drive := Copy(Folder, 1, 3);
  if (Copy(Folder, 2, 2) <> ':\') or (GetDriveType(Drive) <> FixedDrive) then
    Result := 'Choose a folder on a drive inside this PC for your data.'
  else if not GetVolumeInformation(Drive, '', 0, SerialNumber, MaxNameLength, Features, '', 0) or ((Features and SupportsPermissions) = 0) then
    Result := 'Choose a drive formatted as NTFS for your data, so that your history can be protected.';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Problem: String;
begin
  Result := True;
  if CurPageID <> DataPage.ID then Exit;
  Problem := FindDataFolderProblem;
  Result := Problem = '';
  if not Result then SuppressibleMsgBox(Problem, mbError, MB_OK, IDOK);
end;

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
  Result := FindDataFolderProblem;
  if (Result = '') and not CloseNetVanguard then Result := 'Net-Vanguard is still running. Quit it from its icon in the system tray, then try again.';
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

function ShouldDeleteData(const Folder: String): Boolean;
begin
  if UninstallSilent then
    Result := Pos('/DELETEDATA', Uppercase(GetCmdTail)) > 0
  else
    Result := MsgBox('Also delete your traffic history, quotas, upload limits, settings and logs?' + #13#10#13#10 +
      'They are saved in ' + Folder + '. Choose No to keep them for a later installation.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
end;

procedure OfferToDeleteData;
var
  Folder: String;
begin
  if not RegQueryStringValue(HKA, SettingsKey, 'DataFolder', Folder) then Folder := DefaultDataFolder;
  if not ShouldDeleteData(Folder) then Exit;

  DelTree(Folder + '\data', True, True, True);
  DelTree(Folder + '\logs', True, True, True);
  RemoveDir(Folder);
  DelTree(ExpandConstant('{localappdata}\NetVanguard'), True, True, True);
  RegDeleteKeyIncludingSubkeys(HKA, SettingsKey);

  if not UninstallSilent and (DirExists(Folder + '\data') or DirExists(Folder + '\logs')) then
    MsgBox('Some files could not be deleted. You can delete this folder yourself:' + #13#10 + Folder, mbError, MB_OK);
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
