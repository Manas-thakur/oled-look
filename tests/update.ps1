# Starts an old version, lets it update itself from a pretend release on this computer, and checks the new one takes over.
# Works on copies in a temporary folder, with its own settings.
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dir = Join-Path ([IO.Path]::GetTempPath()) "oledlook-update-$PID"
$exe = "$dir\app\OledLook.exe"
New-Item -ItemType Directory -Force "$dir\app", "$dir\new", "$dir\data" | Out-Null
& "$repo\build.ps1" -Version 0.0.1 -Out $exe
& "$repo\build.ps1" -Version 99.0.0 -Out "$dir\new\OledLook.exe"
Compress-Archive "$dir\new\OledLook.exe" "$dir\OLED-Look-99.0.0-windows-portable.zip"
$port = 8765
$server = Start-Process python -ArgumentList "`"$repo\tests\release.py`"", $port, "`"$dir\OLED-Look-99.0.0-windows-portable.zip`"" -PassThru -WindowStyle Hidden
$env:OLEDLOOK_DIR = "$dir\data"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
$A = [Windows.Automation.AutomationElement]
$script:fail = 0
function Check($what, $ok) { if ($ok) { "PASS  $what" } else { "FAIL  $what"; $script:fail++ } }
function Get-Version { [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString(3) }
function Get-App { Get-Process OledLook -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dir\*" } }
function Wait-For([scriptblock]$what, $seconds = 20) { for ($i = 0; $i -lt $seconds * 4; $i++) { if (& $what) { return $true }; Start-Sleep -Milliseconds 250 }; $false }
function Get-Root { $script:p = Get-App | Select-Object -First 1; [void](Wait-For { $script:p.Refresh(); $script:p.MainWindowHandle -ne 0 }); $A::FromHandle($script:p.MainWindowHandle) }
function Find-El($name, $type) {
  $root.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($A::NameProperty, $name)), (New-Object Windows.Automation.PropertyCondition($A::ControlTypeProperty, [Windows.Automation.ControlType]::$type)))))
}
function Invoke-El($name) { (Find-El $name Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Open-Settings { (Find-El 'Settings' RadioButton).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 500 }

try {
  $env:OLEDLOOK_UPDATES = "http://127.0.0.1:$port/bad.json"
  Start-Process $exe; Start-Sleep 2; $root = Get-Root; Open-Settings
  Invoke-El 'Check for updates'
  Check 'a wrong checksum is refused' (Wait-For { Find-El "Couldn't update: the download didn't match its checksum." Text })
  Check 'and changes nothing' ((Get-Version) -eq '0.0.1' -and -not (Test-Path "$exe.new"))
  Invoke-El 'Quit and restore display'; [void](Wait-For { -not (Get-App) })

  $env:OLEDLOOK_UPDATES = "http://127.0.0.1:$port/good.json"
  Start-Process $exe; Start-Sleep 2; $root = Get-Root; $old = $script:p.Id; Open-Settings
  Invoke-El 'Check for updates'
  Check 'the update installs while the app runs' ((Wait-For { Find-El 'Restart to update' Button }) -and (Get-Version) -eq '99.0.0')
  Invoke-El 'Restart to update'
  Check 'the old version closes and the new one opens' (Wait-For { $n = @(Get-App); $n.Count -eq 1 -and $n[0].Id -ne $old })
  $root = Get-Root; Start-Sleep 1; Open-Settings
  Check 'the new version is running' ([bool](Find-El 'OLED Look 99.0.0. Free and open source under the MIT license.' Text))
  Check 'the old version is cleaned up' (Wait-For { -not (Test-Path "$exe.old") })
  Invoke-El 'Check for updates'
  Check 'it knows it is up to date' (Wait-For { Find-El 'You have the latest version, 99.0.0.' Text })
  Invoke-El 'Quit and restore display'; Check 'it quits' (Wait-For { -not (Get-App) })
} finally {
  Get-App | Stop-Process -Confirm:$false
  Stop-Process -Id $server.Id -Confirm:$false
  Start-Sleep 1
  Remove-Item $dir -Recurse -Confirm:$false
}
if ($script:fail) { "$script:fail FAILED"; exit 1 }
'ALL PASSED'
