$ErrorActionPreference = 'Stop'
$fxc = $env:FXC
if (-not $fxc) { $fxc = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\fxc.exe' }
if (-not (Test-Path $fxc)) { throw "fxc.exe not found: $fxc (set FXC)" }
$failed = 0
$viz = Join-Path $PSScriptRoot '..\Pylon\Viz\Shaders' | Resolve-Path
foreach ($f in Get-ChildItem $viz -Filter *.hlsl) {
    $id = $f.BaseName
    $prof = if ($id -eq 'Vs') { 'vs_5_0' } else { 'ps_5_0' }
    $out = Join-Path $viz "$id.cso"
    & $fxc /nologo /T $prof /E main /O3 /I $viz /Fo $out $f.FullName
    if ($LASTEXITCODE -ne 0) { Write-Host "FAIL viz $id" -ForegroundColor Red; $failed++; continue }
    Write-Host ("viz {0,-10} {1}  {2} bytes" -f $id, $prof, (Get-Item $out).Length)
}
if ($failed) { exit 1 }
