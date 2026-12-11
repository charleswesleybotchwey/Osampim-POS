; Osampim POS Server - one-click Windows installer (Sprint 5.4).
; Built by CI (job "Windows installer"): ISCC /DAppVersion=0.23.0 /DPayload=<folder with server\, pgsql\ and scripts\> osampim.iss
; Brings its own PostgreSQL, so nothing else is installed first. Running a newer setup over an older one upgrades and keeps the data;
; the server's Update button runs it silently (/VERYSILENT).

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Payload
  #define Payload "..\..\payload"
#endif

[Setup]
AppId={{9C4E2B71-5F3A-4D8E-9B61-0A7F3C2D5E14}
AppName=Osampim POS Server
AppVersion={#AppVersion}
AppVerName=Osampim POS Server {#AppVersion}
AppPublisher=Osampim
VersionInfoVersion={#AppVersion}
DefaultDirName=C:\Osampim
DisableDirPage=yes
DisableProgramGroupPage=yes
DefaultGroupName=Osampim
DisableReadyPage=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=output
OutputBaseFilename=Osampim-Setup-{#AppVersion}
SetupIconFile=osampim.ico
UninstallDisplayIcon={app}\Server\Osampim.Api.exe
UninstallDisplayName=Osampim POS Server
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
SetupLogging=yes

[Messages]
WelcomeLabel2=This installs the Osampim server on this PC, with its own database.%n%nEvery till, tablet and phone on the hotel network then connects to this PC. Keep it switched on and plugged into a UPS.%n%nIf Osampim is already installed, it is updated and your data is kept.
FinishedLabel=Osampim is installed and running.%n%nOpen it now to name your business and create the owner account. Tills find this server by themselves; phones and tablets connect from Settings > Terminals > Connect a device.

[Files]
Source: "{#Payload}\server\*"; DestDir: "{app}\Server"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "{#Payload}\pgsql\*"; DestDir: "{app}\pgsql"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "{#Payload}\scripts\*"; DestDir: "{app}\Setup"; Flags: ignoreversion

[Icons]
Name: "{group}\Open Osampim"; Filename: "http://localhost:5000/"
Name: "{group}\Turn on remote access"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Setup\enable-remote-access.ps1"""; Comment: "Private access from anywhere with Tailscale"; IconFilename: "{app}\Server\Osampim.Api.exe"
Name: "{group}\Turn off remote access"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Setup\enable-remote-access.ps1"" -Off"; IconFilename: "{app}\Server\Osampim.Api.exe"

[Run]
Filename: "http://localhost:5000/"; Description: "Open Osampim to finish set-up"; Flags: postinstall shellexec nowait skipifsilent

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Setup\uninstall-server.ps1"""; Flags: runhidden waituntilterminated; RunOnceId: "OsampimRemoveServices"

[UninstallDelete]
Type: files; Name: "{app}\Setup\install.log"

[Code]
procedure StopService(const Name: String);
var
  Code: Integer;
begin
  // net stop waits until the service has stopped (sc stop only asks).
  Exec(ExpandConstant('{sys}\net.exe'), 'stop ' + Name + ' /y', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

// Stops the server and its database before the files are replaced (an upgrade, or the Update button).
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  I: Integer;
begin
  StopService('OsampimPos');
  StopService('OsampimDb');
  for I := 1 to 4 do Sleep(500);
  Result := '';
end;

// Sets up the database, settings, services and firewall, updates the database and starts the server.
procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
  Log: String;
begin
  if CurStep = ssPostInstall then
  begin
    Log := ExpandConstant('{app}\Setup\install.log');
    WizardForm.StatusLabel.Caption := 'Setting up the database and starting the server. This takes a few minutes...';
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\Setup\install-server.ps1') + '" -SkipCopy -BundledPostgres -InstallDir "' +
      ExpandConstant('{app}\Server') + '" -LogFile "' + Log + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    begin
      SuppressibleMsgBox('Osampim was copied to this PC, but setting it up did not finish.' + #13#10#13#10 +
        'The details are in ' + Log + '. Send that file to support, or run this setup again.', mbError, MB_OK, IDOK);
    end;
  end;
end;
