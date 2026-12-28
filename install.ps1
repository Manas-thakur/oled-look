# Installs OLED Look for the current user, with a Start menu shortcut. No admin needed.
#   install.ps1              install or update
#   install.ps1 -Uninstall   remove the app (your profiles in ~\oled-look are kept)
param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$dir = Join-Path $env:LOCALAPPDATA 'Programs\OLED Look'
$exe = Join-Path $dir 'OledLook.exe'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'OLED Look.lnk'

if (Get-Process OledLook -ErrorAction SilentlyContinue) {
  throw 'OLED Look is running. Right-click its tray icon, choose "Quit and restore display", then run this again.'
}

if ($Uninstall) {
  Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name OledLook -ErrorAction SilentlyContinue
  foreach ($f in $link, $exe) { if (Test-Path $f) { Remove-Item $f } }
  if ((Test-Path $dir) -and -not (Get-ChildItem $dir -Force)) { Remove-Item $dir }
  'OLED Look removed. Your profiles are still in ' + (Join-Path $env:USERPROFILE 'oled-look')
  return
}

$built = Join-Path $PSScriptRoot 'OledLook.exe'
if (-not (Test-Path $built)) { & (Join-Path $PSScriptRoot 'build.ps1') }
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item $built $exe -Force
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
$s.TargetPath = $exe
$s.WorkingDirectory = $dir
$s.Description = 'Display profiles with deeper blacks and richer color'
$s.Save()
"Installed to $exe"
"Start menu shortcut: $link"
