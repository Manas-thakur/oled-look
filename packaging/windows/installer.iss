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
; Asks the user to quit the running app first, so it can put the display back itself.
AppMutex=Local\OledLook.Running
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
