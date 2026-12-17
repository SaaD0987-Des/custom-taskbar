; Custom Taskbar — Inno Setup 6 installer script
;
; Build (from the repository root, after `dotnet publish ... -o publish`):
;   ISCC.exe /DAppVersion=0.1.0 installer\CustomTaskbar.iss
;
; Paths in this script are relative to this file's folder (installer\).
; The published exe is expected at ..\publish\CustomTaskbar.exe and the
; finished installer is written to ..\dist\CustomTaskbar-Setup-<version>.exe.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

#define AppName "Custom Taskbar"
#define AppPublisher "Custom Taskbar"
#define AppExeName "CustomTaskbar.exe"
#define AppURL "https://github.com/SaaD0987-Des/custom-taskbar"

[Setup]
AppId={{8F3A2C41-6B7D-4E9A-A1C2-5D0E9B7F3A21}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
AppUpdatesURL={#AppURL}/releases
DefaultDirName={autopf}\CustomTaskbar
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename=CustomTaskbar-Setup-{#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; Per-user install: no administrator rights required.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Ask Windows to close the running app before replacing files.
CloseApplications=yes
RestartApplications=no
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExeName}
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked
Name: "startup"; Description: "Start Custom Taskbar with Windows"; GroupDescription: "Startup:"; Flags: unchecked

[Files]
Source: "..\publish\CustomTaskbar.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Registry]
; Optional start-with-Windows (per-user Run key, no admin needed).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "CustomTaskbar"; ValueData: """{app}\{#AppExeName}"""; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch {#AppName} now"; Flags: nowait postinstall skipifsilent unchecked

[UninstallRun]
; Restore the Windows taskbar before the app is removed. Runs even if the
; app is not currently running; failures here must not block uninstall.
Filename: "{app}\{#AppExeName}"; Parameters: "--restore-taskbar"; Flags: runhidden waituntilterminated; RunOnceId: "RestoreWindowsTaskbar"

[Code]
procedure KillRunningApp;
var
  ResultCode: Integer;
begin
  { CloseApplications handles the graceful path; this is a fallback so the
    single-file exe is never locked while it is replaced or removed. }
  Exec('taskkill.exe', '/IM {#AppExeName} /F', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  KillRunningApp;
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    { [UninstallRun] restores the Windows taskbar first; then make sure no
      process still holds the exe before files are deleted. }
    KillRunningApp;
  end;
end;
