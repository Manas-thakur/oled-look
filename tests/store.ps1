# Installs the test-signed Store package, uses it, and removes it. Trusts a throwaway certificate for the whole computer,
# so this is only for GitHub's machines, which are thrown away afterwards.
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'Only run this on a throwaway computer.' }
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Import-Certificate "$repo\dist\store\test.cer" -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
Add-AppxPackage (Get-Item "$repo\dist\store\*-test.msix").FullName
$pack = Get-AppxPackage *OLEDLook*
"installed: $($pack.PackageFullName)"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
$A = [Windows.Automation.AutomationElement]
function Find-El($name, $type) { $root.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($A::NameProperty, $name)), (New-Object Windows.Automation.PropertyCondition($A::ControlTypeProperty, [Windows.Automation.ControlType]::$type))))) }
function Check($what, $ok) { if ($ok) { "PASS  $what" } else { throw "FAIL  $what" } }
$state = "HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\$($pack.PackageFamilyName)\OledLook"
try {
  Start-Process "shell:AppsFolder\$($pack.PackageFamilyName)!App"
  for ($i = 0; $i -lt 40; $i++) { $p = Get-Process OledLook -ErrorAction SilentlyContinue | Select-Object -First 1; if ($p -and $p.MainWindowHandle -ne 0) { break }; Start-Sleep -Milliseconds 500 }
  Start-Sleep 2; $p.Refresh()
  Check "it opens, from the package ($($p.MainWindowTitle))" ($p.MainWindowTitle -eq 'OLED Look' -and $p.Path -like "$($pack.InstallLocation)*")
  $root = $A::FromHandle($p.MainWindowHandle)
  (Find-El 'Settings' RadioButton).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
  Check 'updates are left to the Store' (-not (Find-El 'Check for updates' Button) -and -not (Find-El 'Update automatically' CheckBox))
  $s = (Find-El 'Start with Windows' CheckBox).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
  Check 'start with Windows is off at first' ($s.Current.ToggleState -eq 'Off')
  $s.Toggle(); Start-Sleep 2
  Check "start with Windows turns on (state $((Get-ItemProperty $state).State))" ($s.Current.ToggleState -eq 'On' -and (Get-ItemProperty $state).State -eq 2)
  $s.Toggle(); Start-Sleep 2
  Check 'and off' ($s.Current.ToggleState -eq 'Off')
  (Find-El 'Quit and restore display' Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
  Check 'it quits' ($p.WaitForExit(10000))
  Check 'nothing went wrong on the way' (-not (Test-Path "$env:USERPROFILE\oled-look\errors.log"))
} finally {
  if (Test-Path "$env:USERPROFILE\oled-look\errors.log") { Get-Content "$env:USERPROFILE\oled-look\errors.log" }
  Get-Process OledLook -ErrorAction SilentlyContinue | Stop-Process
  $pack | Remove-AppxPackage
}
'ALL PASSED'
