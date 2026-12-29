# Builds the Microsoft Store package into dist\store. Needs OledLook.exe (build.ps1) and the Windows SDK.
# The three names come from Partner Center > your app > Product identity. The Store signs the package itself.
#   msix.ps1                  package to upload to the Store
#   msix.ps1 -TestCertificate signed with a throwaway certificate, to try it on a test computer
param(
  [string]$Name = 'Manas-thakur.OLEDLook',
  [string]$Publisher = 'CN=00000000-0000-0000-0000-000000000000',
  [string]$PublisherName = 'Manas-thakur',
  [switch]$TestCertificate
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$version = (Get-Content "$repo\VERSION" -Raw).Trim() + '.0'
$tools = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
if (-not $tools) { throw 'The Windows SDK is not installed.' }
$work = Join-Path ([IO.Path]::GetTempPath()) "oledlook-msix-$PID"
New-Item -ItemType Directory -Force "$work\Assets", "$repo\dist\store" | Out-Null
try {
  Copy-Item "$repo\OledLook.exe", "$repo\LICENSE" $work
  Add-Type -AssemblyName System.Drawing
  $icon = [Drawing.Image]::FromFile("$repo\assets\icon.png")
  foreach ($i in @(@('Square44x44Logo', 44), @('Square44x44Logo.targetsize-24_altform-unplated', 24), @('Square44x44Logo.targetsize-48_altform-unplated', 48), @('Square150x150Logo', 150), @('StoreLogo', 50))) {
    $size = $i[1]; $inner = if ($size -eq 150) { 84 } else { $size }
    $b = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($b); $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $g.DrawImage($icon, [int](($size - $inner) / 2), [int](($size - $inner) / 2), $inner, $inner); $g.Dispose()
    $b.Save("$work\Assets\$($i[0]).png", [Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
  }
  $icon.Dispose()
  @"
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:desktop="http://schemas.microsoft.com/appx/manifest/desktop/windows10" xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap desktop rescap">
  <Identity Name="$Name" Publisher="$Publisher" Version="$version" ProcessorArchitecture="x64"/>
  <Properties><DisplayName>OLED Look</DisplayName><PublisherDisplayName>$PublisherName</PublisherDisplayName><Logo>Assets\StoreLogo.png</Logo></Properties>
  <Resources><Resource Language="en-us"/></Resources>
  <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.18362.0" MaxVersionTested="10.0.26100.0"/></Dependencies>
  <Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities>
  <Applications>
    <Application Id="App" Executable="OledLook.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="OLED Look" Description="Display profiles with deeper blacks and richer color" BackgroundColor="transparent" Square150x150Logo="Assets\Square150x150Logo.png" Square44x44Logo="Assets\Square44x44Logo.png"/>
      <Extensions>
        <desktop:Extension Category="windows.startupTask" Executable="OledLook.exe" EntryPoint="Windows.FullTrustApplication">
          <desktop:StartupTask TaskId="OledLook" Enabled="false" DisplayName="OLED Look"/>
        </desktop:Extension>
      </Extensions>
    </Application>
  </Applications>
</Package>
"@ | Set-Content "$work\AppxManifest.xml" -Encoding utf8
  # The index Windows needs to find the icons by size.
  Push-Location $work
  try {
    & "$($tools.DirectoryName)\makepri.exe" createconfig /cf "$work\..\oledlook-pri-$PID.xml" /dq en-US /o | Out-Null
    & "$($tools.DirectoryName)\makepri.exe" new /pr $work /cf "$work\..\oledlook-pri-$PID.xml" /mn "$work\AppxManifest.xml" /of "$work\resources.pri" /o | Out-Null
    if ($LASTEXITCODE) { throw 'makepri failed.' }
  } finally { Pop-Location; Remove-Item "$work\..\oledlook-pri-$PID.xml" -ErrorAction SilentlyContinue }
  $out = "$repo\dist\store\OLED-Look-$((Get-Content "$repo\VERSION" -Raw).Trim())-store.msix"
  if ($TestCertificate) { $out = $out -replace '-store', '-test' }
  & $tools.FullName pack /d $work /p $out /o | Select-Object -Last 3
  if ($LASTEXITCODE) { throw 'makeappx failed.' }
  if ($TestCertificate) {
    $c = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature -FriendlyName 'OLED Look test' -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddDays(2) -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
    & "$($tools.DirectoryName)\signtool.exe" sign /fd SHA256 /sha1 $c.Thumbprint $out
    if ($LASTEXITCODE) { throw 'signtool failed.' }
    Export-Certificate -Cert $c -FilePath "$repo\dist\store\test.cer" | Out-Null
  }
  "Built $out"
} finally { Remove-Item $work -Recurse -Force -Confirm:$false }
