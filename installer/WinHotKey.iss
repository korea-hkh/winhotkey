; WinHotKey Inno Setup 6 Installer Script (F-15: Per-user Installer)
; Build via: iscc /DAppVersion=1.2.0 /DSourceDir="..\dist\_stage_installer" /DOutputDir="..\dist" installer\WinHotKey.iss

#ifndef AppVersion
  #define AppVersion "1.2.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\dist\_stage_installer"
#endif

#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

#define MyAppName "WinHotKey"
#define MyAppPublisher "WinHotKey"
#define MyAppURL "https://github.com/korea-hkh/winhotkey"
#define MyAppExeName "WinHotKey.exe"

[Setup]
AppId={{7B6E8E5A-9D4C-4F12-A3E7-4B8F2C1D9A60}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppVerName={#MyAppName} {#AppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\{#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE.txt
OutputDir={#OutputDir}
OutputBaseFilename=WinHotKey-{#AppVersion}-Setup
SetupIconFile=..\src\WinHotKey\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} {#AppVersion}
; Per-user installation (no UAC admin elevation required, matches asInvoker)
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19045
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
korean.AutoStartTask=Windows 로그인 시 자동 실행 (트레이로 시작)
english.AutoStartTask=Start automatically when signing in to Windows (minimized to tray)
korean.RemoveUserDataPrompt=저장된 단축키 설정(%APPDATA%\WinHotKey)과 로그(%LOCALAPPDATA%\WinHotKey)도 함께 삭제하시겠습니까?
english.RemoveUserDataPrompt=Do you also want to delete saved hotkey settings (%APPDATA%\WinHotKey) and logs (%LOCALAPPDATA%\WinHotKey)?

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "{cm:AutoStartTask}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Publish outputs (excluding portable.flag / user config.json so installed app runs in Standard mode)
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "portable.flag,config.json,config.json.*"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Matches StartupService.cs exactly: HKCU\Software\Microsoft\Windows\CurrentVersion\Run\WinHotKey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "WinHotKey"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunSubKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValueName = 'WinHotKey';

procedure StopRunningWinHotKey();
var
  ResultCode: Integer;
begin
  // WinHotKey hides to tray on WM_CLOSE, so ensure any running instance exits cleanly before overwriting/uninstalling
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM WinHotKey.exe /T /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningWinHotKey();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningWinHotKey();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  AppDataDir: String;
  LocalAppDataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    // F-15: Always clean up HKCU autostart entry even if enabled inside the app rather than during setup
    RegDeleteValue(HKCU, RunSubKey, RunValueName);

    // Optionally clean up user config & logs during interactive uninstall (default: keep)
    if not UninstallSilent then
    begin
      AppDataDir := ExpandConstant('{userappdata}\WinHotKey');
      LocalAppDataDir := ExpandConstant('{localappdata}\WinHotKey');
      if DirExists(AppDataDir) or DirExists(LocalAppDataDir) then
      begin
        if MsgBox(CustomMessage('RemoveUserDataPrompt'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        begin
          if DirExists(AppDataDir) then
            DelTree(AppDataDir, True, True, True);
          if DirExists(LocalAppDataDir) then
            DelTree(LocalAppDataDir, True, True, True);
        end;
      end;
    end;
  end;
end;
