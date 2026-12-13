#ifndef AppVersion
  #error AppVersion must be supplied by scripts\Build-Installer.ps1.
#endif

[Setup]
AppId={{69E4CBC5-EBF9-49A3-B1E2-32414EBC608C}
AppName=GhostPad
AppVersion={#AppVersion}
AppVerName=GhostPad {#AppVersion}
DefaultDirName={autopf}\GhostPad
DisableDirPage=yes
DefaultGroupName=GhostPad
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
PrivilegesRequired=admin
OutputDir=..\artifacts\installer
OutputBaseFilename=GhostPad-{#AppVersion}-win-x64-Setup
SetupIconFile=..\src\GhostPad.Settings\Assets\GhostPad.ico
UninstallDisplayIcon={app}\Settings\GhostPad.Settings.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Files]
Source: "..\artifacts\publish\Broker\*"; DestDir: "{app}\Broker"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\artifacts\publish\Settings\*"; DestDir: "{app}\Settings"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\artifacts\native-x64\Release\GhostPad.Native.dll"; DestDir: "{app}\SDK\x64"; Flags: ignoreversion
Source: "..\artifacts\native-x64\Release\GhostPad.Native.lib"; DestDir: "{app}\SDK\x64"; Flags: ignoreversion
Source: "..\artifacts\native-Win32\Release\GhostPad.Native.dll"; DestDir: "{app}\SDK\x86"; Flags: ignoreversion
Source: "..\artifacts\native-Win32\Release\GhostPad.Native.lib"; DestDir: "{app}\SDK\x86"; Flags: ignoreversion
Source: "..\native\ghostpad.h"; DestDir: "{app}\SDK"; Flags: ignoreversion
Source: "..\scripts\Install-GhostPad.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "..\scripts\Manage-InstalledService.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "..\scripts\Manage-InstalledService.ps1"; Flags: dontcopy
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{commonprograms}\GhostPad"; Filename: "{app}\Settings\GhostPad.Settings.exe"
Name: "{commonprograms}\Uninstall GhostPad"; Filename: "{uninstallexe}"

[Code]
var
  SidPage: TInputQueryWizardPage;

function PowerShellPath: String;
begin
  Result := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
end;

procedure InitializeWizard;
var
  ExitCode: Integer;
  Sid: AnsiString;
begin
  SidPage := CreateInputQueryPage(wpWelcome, 'Authorized Windows user',
    'Choose the user allowed to control GhostPad',
    'Setup installs the experimental HIDMaestro driver and local certificate, and a LocalSystem service. ' +
    'Enter your Windows SID (see whoami /user). If you elevated using another account, replace the default SID with your normal user SID.');
  SidPage.Add('Windows user SID:', False);
  if not Exec(PowerShellPath,
    '-NoProfile -NonInteractive -Command "[Security.Principal.WindowsIdentity]::GetCurrent().User.Value | Set-Content -Encoding ascii -LiteralPath ''' +
    ExpandConstant('{tmp}\user-sid.txt') + '''"', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    RaiseException('Unable to determine the current Windows SID.');
  if ExitCode <> 0 then
    RaiseException('Unable to determine the current Windows SID.');
  if not LoadStringFromFile(ExpandConstant('{tmp}\user-sid.txt'), Sid) then
    RaiseException('Unable to read the current Windows SID.');
  SidPage.Values[0] := ExpandConstant('{param:UserSid|' + Trim(String(Sid)) + '}');
end;

function ValidSid: Boolean;
var
  I: Integer;
  Sid: String;
begin
  Sid := SidPage.Values[0];
  Result := (Copy(Sid, 1, 4) = 'S-1-') and (Length(Sid) > 4);
  for I := 5 to Length(Sid) do
    if not (((Sid[I] >= '0') and (Sid[I] <= '9')) or (Sid[I] = '-')) then
      Result := False;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = SidPage.ID then
  begin
    Result := ValidSid;
    if not Result then MsgBox('Enter a Windows SID, for example S-1-5-21-... .', mbError, MB_OK);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  if not ValidSid then
  begin
    Result := 'Invalid authorized Windows SID.';
    Exit;
  end;
  ExtractTemporaryFile('Manage-InstalledService.ps1');
  if not Exec(PowerShellPath,
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{tmp}\Manage-InstalledService.ps1') + '" -Action Stop -BrokerPath "' +
    ExpandConstant('{app}\Broker') + '" -UserSid "' + SidPage.Values[0] + '"',
    '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    Result := 'Unable to prepare the GhostPad service for installation.'
  else if ExitCode <> 0 then
    Result := 'Unable to stop the existing GhostPad service. Check that its installation path and authorized SID match.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ExitCode: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    if not Exec(PowerShellPath,
      '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
      ExpandConstant('{app}\scripts\Install-GhostPad.ps1') + '" -BrokerPath "' +
      ExpandConstant('{app}\Broker') + '" -UserSid "' + SidPage.Values[0] +
      '" -LogPath "' + ExpandConstant('{app}\installation.log') + '"',
      '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
      RaiseException('Unable to run GhostPad service installation.');
    if ExitCode <> 0 then
      RaiseException('GhostPad driver/service installation failed. See ' +
        ExpandConstant('{app}\installation.log') + '.');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ExitCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    if not Exec(PowerShellPath,
      '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
      ExpandConstant('{app}\scripts\Manage-InstalledService.ps1') + '" -Action Uninstall -BrokerPath "' +
      ExpandConstant('{app}\Broker') + '"',
      '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
      RaiseException('Unable to run GhostPad service removal.');
    if ExitCode <> 0 then
      RaiseException('GhostPad service removal failed. Files must not be removed while the service is running.');
  end;
end;
