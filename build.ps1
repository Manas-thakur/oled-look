# Builds OledLook.exe with the C# compiler that ships with Windows. Nothing to install.
# Quit OLED Look from its tray icon first, or the exe is locked.
param([string]$Version, [string]$Out, [string]$Define)   # only for tests: another version, somewhere else, with test hooks
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'src\windows'
if (-not $Version) { $Version = (Get-Content (Join-Path $PSScriptRoot 'VERSION') -Raw).Trim() }
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$ico = Join-Path $src 'app.ico'

if (-not (Test-Path $ico)) {
  Add-Type -AssemblyName System.Drawing
  $sizes = 16, 20, 24, 32, 48, 256
  $pngs = foreach ($s in $sizes) {
    $bmp = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $peach = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 166, 126))
    $ink = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(12, 13, 19))
    $g.FillEllipse($peach, 0, 0, $s - 1, $s - 1)
    $in = $s * 0.12
    $g.FillPie($ink, [single]$in, [single]$in, [single]($s - 1 - 2 * $in), [single]($s - 1 - 2 * $in), 90, 180)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    , $ms.ToArray()
  }
  $w = New-Object IO.BinaryWriter ([IO.File]::Create($ico))
  $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
  $offset = 6 + 16 * $sizes.Count
  for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = [byte]($sizes[$i] % 256)
    $w.Write($d); $w.Write($d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
  }
  foreach ($p in $pngs) { $w.Write([byte[]]$p) }
  $w.Close()
}

$exe = if ($Out) { $Out } else { Join-Path $PSScriptRoot 'OledLook.exe' }
$info = Join-Path ([IO.Path]::GetTempPath()) "OledLook-version-$PID.cs"
"[assembly: System.Reflection.AssemblyVersion(`"$version.0`")]" | Set-Content $info -Encoding ascii
& "$fw\csc.exe" /nologo "/define:NETFRAMEWORK;$Define" /target:winexe /platform:x64 /optimize+ "/out:$exe" "/lib:$fw\WPF" `
  "/win32icon:$ico" "/win32manifest:$src\app.manifest" "/resource:$src\MainWindow.xaml,MainWindow.xaml" "/resource:$ico,app.ico" `
  /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll `
  /r:UIAutomationTypes.dll /r:UIAutomationProvider.dll `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll `
  /r:System.Net.Http.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
  "/r:$env:WINDIR\System32\WinMetadata\Windows.ApplicationModel.winmd" "/r:$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd" /r:System.Runtime.dll `
  "$PSScriptRoot\src\core\Core.cs" "$PSScriptRoot\src\core\Scene.cs" "$PSScriptRoot\src\core\Updates.cs" "$src\Engine.cs" "$src\Update.cs" "$src\StorePackage.cs" "$src\Parts.cs" "$src\App.cs" $info
$code = $LASTEXITCODE
Remove-Item $info
if ($code -ne 0) { throw 'Build failed.' }
"Built $exe"
