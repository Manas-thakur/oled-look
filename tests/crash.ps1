# Makes the app fail in every way it might, and checks that it recovers and the screen comes back. About a minute.
# Then uses the window at random for a while and checks that it stays alive and doesn't grow.
# Works on its own copy, with its own settings.   crash.ps1 [-Seconds 40]
param([int]$Seconds = 40)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dir = Join-Path ([IO.Path]::GetTempPath()) "oledlook-crash-$PID"
$exe = "$dir\app\OledLook.exe"; $json = "$dir\data\profiles.json"; $log = "$dir\data\errors.log"
New-Item -ItemType Directory -Force "$dir\app", "$dir\data" | Out-Null
& "$repo\build.ps1" -Out $exe -Define CRASHTEST
$env:OLEDLOOK_DIR = "$dir\data"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class W {
  delegate bool Each(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(Each e, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern int GetGuiResources(IntPtr p, int kind);
  [DllImport("gdi32.dll", CharSet=CharSet.Unicode)] static extern IntPtr CreateDC(string a, string b, string c, IntPtr d);
  [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr h);
  [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr h, [Out] ushort[] r);
  [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr h, [In] ushort[] r);
  public static IntPtr Find(int pid) { IntPtr f = IntPtr.Zero; EnumWindows(delegate(IntPtr h, IntPtr l) { uint p; GetWindowThreadProcessId(h, out p); var s = new StringBuilder(99); GetWindowText(h, s, 99); if (p == pid && s.ToString() == "OLED Look") f = h; return f == IntPtr.Zero; }, IntPtr.Zero); return f; }
  public static string Ramp() { var r = new ushort[768]; var d = CreateDC("DISPLAY", null, null, IntPtr.Zero); bool ok = GetDeviceGammaRamp(d, r); DeleteDC(d); return ok ? string.Join(",", r) : ""; }
  public static void Put(string s) { var d = CreateDC("DISPLAY", null, null, IntPtr.Zero); SetDeviceGammaRamp(d, Array.ConvertAll(s.Split(','), ushort.Parse)); DeleteDC(d); }
}
"@
$A = [Windows.Automation.AutomationElement]
$script:fail = 0
function Check($what, $ok) { if ($ok) { "PASS  $what" } else { "FAIL  $what"; $script:fail++ } }
function Get-App { @(Get-Process OledLook -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) }
function Wait-For([scriptblock]$what, $seconds = 20) { for ($i = 0; $i -lt $seconds * 5; $i++) { if (& $what) { return $true }; Start-Sleep -Milliseconds 200 }; $false }
function Wait-Window { [void](Wait-For { $n = Get-App; $n.Count -eq 1 -and [W]::Find($n[0].Id) -ne 0 }); $script:p = (Get-App)[0]; $script:h = [W]::Find($script:p.Id); Start-Sleep 1 }
function Send($message, $times = 1) { 1..$times | ForEach-Object { [void][W]::PostMessage($script:h, $message, [IntPtr]::Zero, [IntPtr]::Zero) } }
function Find-El($name, $type) { $root.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($A::NameProperty, $name)), (New-Object Windows.Automation.PropertyCondition($A::ControlTypeProperty, [Windows.Automation.ControlType]::$type))))) }
function Quit-App { Start-Process $exe -Wait; Start-Sleep 1; $script:root = $A::FromHandle([W]::Find((Get-App)[0].Id)); (Find-El 'Settings' RadioButton).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 500; (Find-El 'Quit and restore display' Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); [void](Wait-For { (Get-App).Count -eq 0 }) }

$start = [W]::Ramp()
try {
  '--- failures'
  Start-Process $exe; Wait-Window
  $look = [W]::Ramp(); $curve = $start -and $look -ne $start; "      curve can be read and changed: $curve"
  $first = $script:p.Id
  Send 0x8001; Start-Sleep 1
  Check 'one error in the window: carries on, writes it down' ((Get-App)[0].Id -eq $first -and (Get-Content $log -Raw) -match 'crash test, window')
  Start-Sleep 5
  Send 0x8001 12
  Check 'errors that keep coming: starts again by itself' (Wait-For { $n = Get-App; $n.Count -eq 1 -and $n[0].Id -ne $first })
  Wait-Window; Start-Sleep 5; $second = $script:p.Id
  if ($curve) { Check 'and the profile is back on' ([W]::Ramp() -eq $look) }
  Send 0x8002
  Check 'an error in the background: starts again by itself' (Wait-For { $n = Get-App; $n.Count -eq 1 -and $n[0].Id -ne $second })
  Wait-Window
  Stop-Process -Id $script:p.Id -Confirm:$false; Start-Sleep 1
  Start-Process $exe; Wait-Window; Quit-App
  if ($curve) { Check 'ended by Task Manager: the next run still knows the original curve' ([W]::Ramp() -eq $start) }
  $was = Get-Content $json -Raw
  $lock = [IO.File]::Open($json, 'Open', 'Read', 'None')
  try { Start-Process $exe; Wait-Window; Check 'starts while another program holds the settings file' ((Get-App).Count -eq 1); Quit-App } finally { $lock.Close() }
  Check 'and leaves that file alone' ((Get-Content $json -Raw) -eq $was)

  "--- $Seconds seconds of random use"
  Start-Process $exe; Wait-Window; $root = $A::FromHandle($script:h); $only = $script:p.Id
  Remove-Item $log
  $names = 'OLED look', 'OLED deep', 'Movie night', 'Reading', 'Dark games'
  $sliders = 'Contrast', 'Shadows', 'Extra dim', 'Saturation', 'Warmth'
  $dice = New-Object Random 11; $steps = 0; $end = (Get-Date).AddSeconds($Seconds); $warm = (Get-Date).AddSeconds($Seconds * 0.4); $base = $null
  while ((Get-Date) -lt $end -and (Get-App).Count) {
    try {
      switch ($dice.Next(8)) {
        { $_ -le 2 } { (Find-El $names[$dice.Next(5)] ListItem).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
        { $_ -in 3, 4 } { $s = (Find-El $sliders[$dice.Next(5)] Slider).GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern); 1..5 | ForEach-Object { $s.SetValue($dice.Next([int]$s.Current.Minimum, 101)) } }
        5 { (Find-El 'Off and on' CheckBox).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle() }
        6 { (Find-El @('Automation', 'Settings')[$dice.Next(2)] RadioButton).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
        7 { (Find-El 'New profile' Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
      }
      $steps++
    } catch { }   # that control isn't on this page, or is off
    if (-not $base -and (Get-Date) -gt $warm) { $script:p.Refresh(); $base = @($script:p.HandleCount, [W]::GetGuiResources($script:p.Handle, 0), [W]::GetGuiResources($script:p.Handle, 1)) }
  }
  $script:p.Refresh()
  Check "still the same app after $steps actions" ((Get-App).Count -eq 1 -and (Get-App)[0].Id -eq $only -and $steps -gt 50)
  Check 'no errors written down' (-not (Test-Path $log))
  if (Test-Path $log) { Get-Content $log | Select-Object -First 30 }
  if (-not $script:p.HasExited) {
    $now = @($script:p.HandleCount, [W]::GetGuiResources($script:p.Handle, 0), [W]::GetGuiResources($script:p.Handle, 1))
    "      handles, drawing objects, window objects: $base -> $now, memory $([int]($script:p.PrivateMemorySize64 / 1MB)) MB"
    Check 'nothing piles up' ($now[0] -lt $base[0] * 1.5 + 200 -and $now[1] -lt $base[1] + 300 -and $now[2] -lt $base[2] + 300)
  }
  Quit-App
  if ($curve) { Check 'quit puts the screen back' ([W]::Ramp() -eq $start) }
} finally {
  Get-App | Stop-Process -Confirm:$false
  Start-Sleep 1
  if ($start -and [W]::Ramp() -ne $start) { [W]::Put($start) }
  Remove-Item $dir -Recurse -Confirm:$false
}
if ($script:fail) { "$script:fail FAILED"; exit 1 }
'ALL PASSED'
