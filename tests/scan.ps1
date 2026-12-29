# Scans the finished Windows packages with Microsoft Defender, using today's definitions. Fails if anything is found.
$ErrorActionPreference = 'Stop'
$dist = (Resolve-Path (Join-Path $PSScriptRoot '..\dist')).Path
$mp = Get-ChildItem "$env:ProgramData\Microsoft\Windows Defender\Platform\*\MpCmdRun.exe" -ErrorAction SilentlyContinue | Where-Object { $_.Directory.Name -match '^\d+(\.\d+)+' } | Sort-Object { [version]($_.Directory.Name -replace '-.*') } | Select-Object -Last 1 -ExpandProperty FullName
if (-not $mp) { $mp = "$env:ProgramFiles\Windows Defender\MpCmdRun.exe" }
if (-not (Test-Path $mp)) { throw 'Microsoft Defender is not on this computer, so nothing was scanned.' }
& $mp -SignatureUpdate | Select-Object -Last 1
$open = Join-Path ([IO.Path]::GetTempPath()) "oledlook-scan-$PID"
Expand-Archive "$dist\*-portable.zip" $open
$bad = 0
foreach ($f in @(Get-ChildItem $dist -File) + @(Get-ChildItem $open -File)) {
  $out = & $mp -Scan -ScanType 3 -File $f.FullName -DisableRemediation
  if ($LASTEXITCODE -eq 0 -and "$out" -match 'no threats') { "PASS  no threats in $($f.Name)" } else { "FAIL  threat found, or it couldn't be scanned: $($f.Name)"; $out; $bad++ }
}
Remove-Item $open -Recurse -Confirm:$false
if ($bad) { exit 1 }
