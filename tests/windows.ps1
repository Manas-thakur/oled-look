# Drives the real window and checks what it does. Uses its own settings folder, and puts the screen back at the end.
# .\tests\windows.ps1 [-Shots folder]
param([string]$Shots = (Join-Path $PSScriptRoot '..\shots'))
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path (Join-Path $PSScriptRoot '..\OledLook.exe')).Path
$dir = Join-Path ([IO.Path]::GetTempPath()) "oledlook-ui-$PID"
$json = "$dir\profiles.json"
New-Item -ItemType Directory -Force $dir, $Shots | Out-Null
$Shots = (Resolve-Path $Shots).Path
$env:OLEDLOOK_DIR = $dir

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, WindowsBase
Add-Type -ReferencedAssemblies System.Drawing @"
using System; using System.Runtime.InteropServices; using System.Drawing;
public static class U {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r); struct R { public int L,T,Rt,B; }
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("gdi32.dll", CharSet=CharSet.Unicode)] static extern IntPtr CreateDC(string a, string b, string c, IntPtr d);
  [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr h);
  [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr h, [Out] ushort[] r);
  [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr h, [In] ushort[] r);
  public static ushort[] Ramp() { var r = new ushort[768]; var d = CreateDC("DISPLAY", null, null, IntPtr.Zero); bool ok = GetDeviceGammaRamp(d, r); DeleteDC(d); return ok ? r : null; }
  public static void Put(ushort[] r) { var d = CreateDC("DISPLAY", null, null, IntPtr.Zero); SetDeviceGammaRamp(d, r); DeleteDC(d); }
  public static void Shot(IntPtr h, string f) { R r; GetWindowRect(h, out r); using (var b = new Bitmap(r.Rt-r.L, r.B-r.T)) { using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); } b.Save(f); } }
}
"@
[void][U]::SetProcessDpiAwarenessContext([IntPtr]-4)
$A = [Windows.Automation.AutomationElement]
$script:fail = 0
function Check($what, $ok) { if ($ok) { "PASS  $what" } else { "FAIL  $what"; $script:fail++ } }
function Find-El($name, $type) {
  $c = New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($A::NameProperty, $name)), (New-Object Windows.Automation.PropertyCondition($A::ControlTypeProperty, [Windows.Automation.ControlType]::$type)))
  $e = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $c)
  if (-not $e) { throw "no $type called '$name'" }
  $e
}
function Invoke-El($name) { (Find-El $name Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 600 }
function Select-El($name, $type = 'ListItem') { (Find-El $name $type).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 900 }
function Set-Slider($name, $v) { (Find-El $name Slider).GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue($v); Start-Sleep -Milliseconds 900 }
function Switch-El($name) { (Find-El $name CheckBox).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep -Milliseconds 900 }
function Shoot($name) { Start-Sleep -Milliseconds 400; [U]::Shot($h, "$Shots\$name.png") }
function Read-Saved { Get-Content $json -Raw | ConvertFrom-Json }
function Same($a, $b) { ($a -join ',') -eq ($b -join ',') }

$start = [U]::Ramp()
$p = Start-Process $exe -PassThru
try {
  for ($i = 0; $i -lt 40 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 500; $p.Refresh() }
  Start-Sleep 2; $h = $p.MainWindowHandle
  Check "window opens ($($p.MainWindowTitle))" ($p.MainWindowTitle -eq 'OLED Look')
  $root = $A::FromHandle($h)
  $look = [U]::Ramp()
  # Some virtual screens have no adjustable curve; everything else still gets checked there.
  $curve = $look -and -not (Same $start $look)
  "      curve can be read and changed: $curve"

  Select-El 'Settings' RadioButton
  Switch-El 'Keyboard shortcuts'; Check 'shortcuts can be turned off' ((Read-Saved).Shortcuts -eq $false)
  Shoot 'settings'
  Select-El 'Automation' RadioButton; Shoot 'automation-off'
  Switch-El 'Schedule'; Switch-El 'Apps and games'
  $s = Read-Saved; Check 'schedule starts with two times' ($s.ScheduleOn -and $s.Schedule.Count -eq 2 -and $s.AppsOn)
  Check 'schedule picks the profile for now' ($s.Active -eq $(if ((Get-Date).Hour -ge 7 -and (Get-Date).Hour -lt 21) { 'OLED look' } else { 'Reading' }))
  Shoot 'automation'
  Switch-El 'Schedule'; Switch-El 'Apps and games'

  Select-El 'Dark games'; Select-El 'OLED look'; $look = [U]::Ramp(); Shoot 'profile'
  Switch-El 'Off and on'; Check 'off is saved' ((Read-Saved).Off)
  if ($curve) { Check 'off shows the original curve' (Same $start ([U]::Ramp())) }
  Shoot 'off'
  Switch-El 'Off and on'; Check 'on again' (-not (Read-Saved).Off)
  if ($curve) { Check 'on brings the profile back' (Same $look ([U]::Ramp())) }

  Select-El 'Reading'; Check 'picking a profile saves it' ((Read-Saved).Active -eq 'Reading')
  if ($curve) { Check 'picking a profile changes the screen' (-not (Same $look ([U]::Ramp()))) }
  Shoot 'reading'
  $before = [U]::Ramp(); $was = ((Read-Saved).Profiles | Where-Object Name -eq 'Reading').Contrast
  Set-Slider 'Contrast' 90; Set-Slider 'Extra dim' 20; $r = (Read-Saved).Profiles | Where-Object Name -eq 'Reading'
  Check 'sliders save' ($r.Contrast -eq 90 -and $r.Dim -eq 20)
  Invoke-El 'Reset Extra dim'; Start-Sleep 1; Check 'one slider resets alone' ((((Read-Saved).Profiles | Where-Object Name -eq 'Reading').Dim -eq 0) -and ((Read-Saved).Profiles | Where-Object Name -eq 'Reading').Contrast -eq 90)
  Invoke-El 'Undo changes'; Start-Sleep 1; Check 'undo restores the profile' (((Read-Saved).Profiles | Where-Object Name -eq 'Reading').Contrast -eq $was)
  if ($curve) { Check 'undo restores the screen' (Same $before ([U]::Ramp())) }

  Invoke-El 'New profile'
  (Find-El 'Profile name' Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('My test'); (Find-El 'Contrast' Slider).SetFocus(); Start-Sleep 1
  $s = Read-Saved; Check 'new profile created and renamed' ($s.Active -eq 'My test' -and $s.Profiles.Count -eq 7)
  Invoke-El 'More actions'; Shoot 'menu'
  $menu = $A::RootElement.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($A::NameProperty, 'Delete')), (New-Object Windows.Automation.PropertyCondition($A::ProcessIdProperty, $p.Id)))))
  $menu.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
  Check 'delete removes it' ((Read-Saved).Profiles.Count -eq 6)
  Shoot 'deleted'
  Invoke-El 'Undo delete'; Check 'undo brings it back' ((Read-Saved).Profiles.Count -eq 7 -and (Read-Saved).Active -eq 'My test')

  [void][U]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero); Start-Sleep 1
  Check 'closing hides to the tray, app keeps running' (-not [U]::IsWindowVisible($h) -and -not $p.HasExited)
  $q = Start-Process $exe -PassThru; [void]$q.WaitForExit(8000); Start-Sleep 1
  Check 'opening it again shows the first window' ($q.HasExited -and [U]::IsWindowVisible($h))
  Select-El 'Settings' RadioButton
  Invoke-El 'Quit and restore display'; [void]$p.WaitForExit(8000)
  Check 'quit closes the app' $p.HasExited
  if ($curve) { Check 'quit puts the screen back' (Same $start ([U]::Ramp())) }
} finally {
  if (-not $p.HasExited) { Stop-Process -Id $p.Id -Confirm:$false; Start-Sleep 1 }
  if ($start -and -not (Same $start ([U]::Ramp()))) { [U]::Put($start) }
  Remove-Item $dir -Recurse -Confirm:$false
}
if ($script:fail) { "$script:fail FAILED"; exit 1 }
'ALL PASSED'
