; Inno-Setup-Skript für QuadCastSync
#define AppName "QuadCastSync"
#define AppVersion GetEnv("APP_VERSION")
#if AppVersion == ""
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{8C1F0E7A-5B7D-4E7A-9F55-3A2B9C6D1E42}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=IngoPodolak
AppPublisherURL=https://github.com/IngoPodolak/quadcast-sync
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=QuadCastSync-Setup-{#AppVersion}
SetupIconFile=..\assets\QuadCastSync.ico
UninstallDisplayIcon={app}\QuadCastSync.exe
UninstallDisplayName={#AppName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "autostart"; Description: "QuadCastSync mit Windows starten"; GroupDescription: "Zusätzlich:"

[Files]
Source: "..\build\QuadCastSync.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\QuadCastSync.exe"
Name: "{userprograms}\{#AppName} Einstellungsdatei"; Filename: "notepad.exe"; Parameters: """{app}\QuadCastSync.ini"""

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "QuadCastSync"; ValueData: """{app}\QuadCastSync.exe"""; Tasks: autostart

[Run]
Filename: "{app}\QuadCastSync.exe"; Description: "QuadCastSync jetzt starten"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\QuadCastSync.ini"
Type: files; Name: "{app}\QuadCastSync.log"

[Code]
procedure StopApp();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/im QuadCastSync.exe /f', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopApp();
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopApp();
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'QuadCastSync');
  end;
end;
