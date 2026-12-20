; Sony ZV-E10 AutoCopy — Inno Setup 6 Script
; Non-admin per-user installer with SR (Latin) / EN language support

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\dist\publish"
#endif

#define MyAppName "Sony ZV-E10 AutoCopy"
#define MyAppExeName "SonyZVE10AutoCopy.exe"
#define MyAppPublisher "Sony ZV-E10 AutoCopy Contributors"
#define MyAppURL "https://github.com/lexa-rg/SonyZVE10AutoCopy"

[Setup]
AppId={{8E9D2A15-6F3C-4B7A-9E41-5D3C2A8B7E10}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={localappdata}\SonyZVE10AutoCopy
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist\installer
OutputBaseFilename=SonyZVE10AutoCopy_Setup
SetupIconFile=..\src\SonyZVE10AutoCopy\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=yes
UsePreviousLanguage=no
AppMutex=Local\SonyZVE10AutoCopy_SingleInstance
CloseApplications=force
RestartApplications=no

[Languages]
Name: "sr"; MessagesFile: "compiler:Default.isl,SerbianLatin.isl"; InfoBeforeFile: "info-sr.txt"
Name: "en"; MessagesFile: "compiler:Default.isl"; InfoBeforeFile: "info-en.txt"

[CustomMessages]
sr.AdditionalTasks=Dodatne opcije:
en.AdditionalTasks=Additional options:
sr.AutoStartTask=Pokreni automatski sa Windows-om
en.AutoStartTask=Start automatically with Windows
sr.DesktopIconTask=Kreiraj prečicu na radnoj površini (Desktop)
en.DesktopIconTask=Create a Desktop shortcut
sr.LaunchMinimized=Pokreni {#MyAppName} u pozadini (System Tray)
en.LaunchMinimized=Start {#MyAppName} in the background (System Tray)

[Tasks]
Name: "autostart"; Description: "{cm:AutoStartTask}"; GroupDescription: "{cm:AdditionalTasks}"
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalTasks}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "SonyZVE10AutoCopy"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--minimized"; Description: "{cm:LaunchMinimized}"; Flags: nowait postinstall skipifsilent

[Code]
procedure CloseRunningApp();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#MyAppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(400);
end;

function InitializeSetup(): Boolean;
begin
  CloseRunningApp();
  Result := True;
end;

function InitializeUninstall(): Boolean;
begin
  CloseRunningApp();
  Result := True;
end;

procedure WriteInstallerLanguageToSettings();
var
  SettingsDir, SettingsFile, LangCode, JsonContent, ExistingText: String;
  AnsiText: AnsiString;
  KeyPos, Quote1, Quote2: Integer;
begin
  if ActiveLanguage = 'en' then
    LangCode := 'en'
  else
    LangCode := 'sr';

  SettingsDir := ExpandConstant('{userappdata}\SonyZVE10AutoCopy');
  SettingsFile := SettingsDir + '\settings.json';
  ForceDirectories(SettingsDir);

  if FileExists(SettingsFile) and LoadStringFromFile(SettingsFile, AnsiText) then
  begin
    ExistingText := String(AnsiText);
    KeyPos := Pos('"Language"', ExistingText);
    if KeyPos > 0 then
    begin
      Quote1 := Pos('"', Copy(ExistingText, KeyPos + 10, Length(ExistingText)));
      if Quote1 > 0 then
      begin
        Quote1 := KeyPos + 9 + Quote1;
        Quote2 := Pos('"', Copy(ExistingText, Quote1 + 1, Length(ExistingText)));
        if Quote2 > 0 then
        begin
          Quote2 := Quote1 + Quote2;
          JsonContent := Copy(ExistingText, 1, Quote1) + LangCode + Copy(ExistingText, Quote2, Length(ExistingText));
          SaveStringToFile(SettingsFile, AnsiString(JsonContent), False);
          Exit;
        end;
      end;
    end;
  end;

  JsonContent := '{' + #13#10 + '  "Language": "' + LangCode + '"' + #13#10 + '}' + #13#10;
  SaveStringToFile(SettingsFile, AnsiString(JsonContent), False);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    WriteInstallerLanguageToSettings();
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'SonyZVE10AutoCopy');
  end;
end;
