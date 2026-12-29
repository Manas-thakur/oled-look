; Per-user Windows installer. Build with: ISCC /DVersion=1.1.0 packaging\windows\installer.iss
; Installs to the same place as install.ps1, so either one can update the other.
[Setup]
AppId={{6B0B4C0E-6B7B-4E57-9C53-0B6C6C1F5C1D}
AppName=OLED Look
AppVersion={#Version}
AppPublisher=Manas-thakur
AppPublisherURL=https://github.com/Manas-thakur/oled-look
DefaultDirName={localappdata}\Programs\OLED Look
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.18362
; Closes the running app the way Windows does at sign-out, so it saves and puts the display back.
CloseApplications=yes
RestartApplications=no
AppCopyright=Copyright (c) 2026 Manas-thakur. MIT License.
AppSupportURL=https://github.com/Manas-thakur/oled-look/issues
AppUpdatesURL=https://github.com/Manas-thakur/oled-look/releases/latest
VersionInfoVersion={#Version}
VersionInfoDescription=OLED Look installer
SetupIconFile=..\..\src\windows\app.ico
UninstallDisplayIcon={app}\OledLook.exe
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
OutputDir=..\..\dist
OutputBaseFilename=OLED-Look-{#Version}-windows-setup

[Files]
Source: "..\..\OledLook.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\OLED Look"; Filename: "{app}\OledLook.exe"; Comment: "Display profiles with deeper blacks and richer color"

[Registry]
; Written by the app's own "Start with Windows" switch; only removed here.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "OledLook"; ValueType: none; Flags: uninsdeletevalue

[UninstallDelete]
; Left behind for a moment when the app updates itself.
Type: files; Name: "{app}\OledLook.exe.old"

[Run]
Filename: "{app}\OledLook.exe"; Description: "Open OLED Look"; Flags: nowait postinstall skipifsilent
; A silent update puts the app back the way it was.
Filename: "{app}\OledLook.exe"; Parameters: "--tray"; Flags: nowait skipifnotsilent; Check: WasRunning

[Code]
var Running: Boolean;

function InitializeSetup: Boolean;
begin
  Running := CheckForMutexes('Local\OledLook.Running');
  Result := True;
end;

function WasRunning: Boolean;
begin
  Result := Running;
end;

function InitializeUninstall: Boolean;
var Code: Integer;
begin
  Exec(ExpandConstant('{app}\OledLook.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := True;
end;
