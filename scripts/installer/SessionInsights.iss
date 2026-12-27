; Per-user installer for Session Insights. It lays down the same self-contained app that the release zip holds,
; in the same folder, so the tray updater keeps working unchanged (it swaps that folder from the zip asset).
; Build: ISCC /DAppVersion=1.2.3 /DSourceDir=<folder with app\ and scripts\> SessionInsights.iss
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\release"
#endif

[Setup]
AppId={{8D1B7E52-5C0A-4B53-9E2B-6F1C3A4D7E90}
AppName=Session Insights
AppVersion={#AppVersion}
AppPublisher=qvotaxon
DefaultDirName={localappdata}\SessionInsights\app
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2
SolidCompression=yes
CloseApplications=no
; Outside {app}, because the updater replaces that whole folder and would delete the uninstaller with it.
UninstallFilesDir={localappdata}\SessionInsights\uninstall
UninstallDisplayName=Session Insights
OutputDir=output
OutputBaseFilename=SessionInsights-Setup
; Off by default. The job that signs passes the folder with the signed uninstaller (scripts/installer/build-setup.ps1).
#ifdef SignedUninstallerDir
SignedUninstaller=yes
SignedUninstallerDir={#SignedUninstallerDir}
#endif

[Files]
Source: "{#SourceDir}\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; The provenance verifier (a pinned gh and the Sigstore trusted root) lives outside {app}: the updater replaces that
; whole folder from the zip it is verifying, and a verifier inside it would be replaced by the file it is checking.
Source: "{#SourceDir}\tools\*"; DestDir: "{localappdata}\SessionInsights\tools"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\scripts\uninstall-task.ps1"; Flags: dontcopy
Source: "{#SourceDir}\scripts\install-task.ps1"; Flags: dontcopy
Source: "{#SourceDir}\scripts\install-tray.ps1"; Flags: dontcopy
Source: "{#SourceDir}\scripts\tray.ps1"; Flags: dontcopy

[InstallDelete]
; A copy of Setup over an install from a source checkout must not keep the marker that makes the tray show its testing aids.
Type: files; Name: "{app}\source-install.marker"

[Registry]
; The per-user handler for session-insights: links (toast clicks). Root: HKA is HKCU here, because Setup never asks for
; administrator rights. uninsdeletekey removes each key at uninstall. Nothing else is written to the registry.
Root: HKA; Subkey: "Software\Classes\session-insights"; ValueType: string; ValueName: ""; ValueData: "URL:Session Insights"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\session-insights"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\session-insights\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\SessionInsights.Open.exe"" ""%1"""; Flags: uninsdeletekey
; The name a browser's "open this link?" prompt shows for the launcher (Chrome, Edge and Firefox read it, measured in #413).
Root: HKA; Subkey: "Software\Classes\Applications\SessionInsights.Open.exe"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "Session Insights"; Flags: uninsdeletekey

[Icons]
; The launcher is SessionInsights.exe (ADR-0028): a GUI-subsystem executable, so no console and no execution policy bypass.
; It has no working folder here, because a process working inside {app} keeps the updater from moving it.
; AppUserModelID is the application id the tray shows toasts for, so Windows attributes them to Session Insights.
Name: "{autoprograms}\Session Insights"; Filename: "{app}\SessionInsights.exe"; IconFilename: "{app}\SessionInsights.Web.exe"; Comment: "Start Session Insights and open the dashboard"; AppUserModelID: "SessionInsights.Desktop"

[Run]
Filename: "{app}\SessionInsights.exe"; Description: "Open Session Insights"; Flags: postinstall skipifsilent nowait

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\uninstall-task.ps1"" -InstallPath ""{app}"""; Flags: runhidden waituntilterminated; RunOnceId: "StopSessionInsights"
; Clears this application's toasts from the Action Center. Setup runs [UninstallRun] before it deletes any file or the data
; folder, and ignores the exit code, so a failure here never stops the uninstall (the script itself always exits 0).
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tray.ps1"" -ClearNotifications"; Flags: runhidden waituntilterminated; RunOnceId: "ClearSessionInsightsNotifications"

[UninstallDelete]
; The updater adds files Setup never logged.
Type: filesandordirs; Name: "{app}"
Type: filesandordirs; Name: "{localappdata}\SessionInsights\tools"

[Code]
function RunScript(const Name, Arguments: String): Integer;
var
  ResultCode: Integer;
begin
  ExtractTemporaryFile(Name);
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\') + Name + '" ' + Arguments,
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    ResultCode := -1;
  Result := ResultCode;
end;

// The command Setup registers for session-insights: links, which is also what the tray's registration check expects.
function ExpectedSchemeCommand: String;
begin
  Result := '"' + ExpandConstant('{app}') + '\SessionInsights.Open.exe" "%1"';
end;

// True when this root holds a session-insights: handler that is not ours. Read only.
function IsForeignScheme(const RootKey: Integer): Boolean;
var
  Command: String;
begin
  Result := False;
  if not RegKeyExists(RootKey, 'Software\Classes\session-insights') then
    Exit;
  Result := not (RegQueryStringValue(RootKey, 'Software\Classes\session-insights\shell\open\command', '', Command)
    and (CompareText(Command, ExpectedSchemeCommand) = 0));
end;

// Another program already owns the session-insights: link type (here or machine wide). Setup tells the user and writes the
// log, then registers its own handler for this user only; uninstall removes that handler again. This only reads.
procedure WarnAboutForeignScheme;
begin
  if IsForeignScheme(HKEY_CURRENT_USER) or IsForeignScheme(HKEY_LOCAL_MACHINE) then
  begin
    Log('Another program has registered the session-insights: link type. Setup registers its own handler for this user.');
    SuppressibleMsgBox('Another program has already registered the session-insights: link type. Setup registers Session Insights as the handler for your account, so notification clicks open Session Insights. Uninstalling Session Insights removes that registration.',
      mbInformation, MB_OK, IDOK);
  end;
end;

// An earlier install must stop before its files are replaced, and install-task.ps1 refuses to run over an existing task.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  WarnAboutForeignScheme;
  // -KeepClaudeProtection: this is an install over an existing one, not an uninstall, so the user's Claude Code deny rules stay.
  if RunScript('uninstall-task.ps1', '-InstallPath "' + ExpandConstant('{app}') + '" -KeepClaudeProtection') <> 0 then
    Result := 'The running Session Insights could not be stopped. Close it and run Setup again.';
end;

// Uninstall leaves nothing behind: the data folder (token, reports, logs, backups) goes too. The folder holds this
// running uninstaller, so it is removed by a detached command once Setup has exited.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    // The settings Windows keeps for this application id once toasts were shown (observed at this exact path). Only this key.
    RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\SessionInsights.Desktop');
    Exec(ExpandConstant('{cmd}'), '/c ping 127.0.0.1 -n 6 >nul & rd /s /q "' + ExpandConstant('{localappdata}\SessionInsights') + '"',
      '', SW_HIDE, ewNoWait, ResultCode);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Args: String;
begin
  if CurStep <> ssPostInstall then
    Exit;

  Args := '-InstallPath "' + ExpandConstant('{app}') + '"';
  ExtractTemporaryFile('tray.ps1'); // install-tray.ps1 copies it from its own folder
  if (RunScript('install-task.ps1', Args + ' -PublishedApp') <> 0) or
     (RunScript('install-tray.ps1', Args) <> 0) then
  begin
    MsgBox('Session Insights was copied but could not be registered to start at logon. Run Setup again, or see the README.', mbError, MB_OK);
    Abort;
  end;
end;
