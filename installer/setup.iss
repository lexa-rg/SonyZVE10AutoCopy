; Sony ZV-E10 AutoCopy — Inno Setup 6 Script
; Non-admin per-user installer with SR (Latin) / EN language support
; Pass /DFrameworkDependent to package a build that needs an installed .NET 8 Desktop Runtime

#ifndef MyAppVersion
  #define MyAppVersion "1.1.1"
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
#ifdef FrameworkDependent
OutputBaseFilename=SonyZVE10AutoCopy_Setup_NoRuntime
#else
OutputBaseFilename=SonyZVE10AutoCopy_Setup
#endif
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
#ifdef FrameworkDependent
sr.RuntimeMissing=Ova verzija zahteva .NET 8 Desktop Runtime (x64), koji nije pronađen na ovom računaru.%n%nDa li želite da prekinete instalaciju i otvorite stranicu za preuzimanje?
en.RuntimeMissing=This version requires the .NET 8 Desktop Runtime (x64), which was not found on this computer.%n%nDo you want to exit Setup and open the download page?
#endif

[Tasks]
Name: "autostart"; Description: "{cm:AutoStartTask}"; GroupDescription: "{cm:AdditionalTasks}"
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalTasks}"; Flags: unchecked

#ifdef FrameworkDependent
[InstallDelete]
; A runtime left over from the self-contained installer would prevent the app from starting
Type: files; Name: "{app}\*.dll"; Check: HasBundledRuntime
#endif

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

#ifdef FrameworkDependent
function HasBundledRuntime(): Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\hostfxr.dll'));
end;

function IsDesktopRuntimeInstalled(): Boolean;
var
  DotNetDir: String;
  FindRec: TFindRec;
begin
  { The .NET installer always writes this key to the 32-bit registry view }
  if not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', DotNetDir) then
    DotNetDir := ExpandConstant('{commonpf64}\dotnet');

  Result := FindFirst(AddBackslash(DotNetDir) + 'shared\Microsoft.WindowsDesktop.App\8.*', FindRec);
  if Result then
    FindClose(FindRec);
end;
#endif

function InitializeSetup(): Boolean;
#ifdef FrameworkDependent
var
  ErrorCode: Integer;
#endif
begin
#ifdef FrameworkDependent
  if not IsDesktopRuntimeInstalled() then
  begin
    if SuppressibleMsgBox(CustomMessage('RuntimeMissing'), mbConfirmation, MB_YESNO, IDNO) = IDYES then
    begin
      ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/8.0', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
      Result := False;
      Exit;
    end;
  end;
#endif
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
