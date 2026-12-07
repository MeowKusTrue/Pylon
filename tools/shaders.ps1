$ErrorActionPreference = 'Stop'
$fxc = $env:FXC
if (-not $fxc) { $fxc = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\fxc.exe' }
if (-not (Test-Path $fxc)) { throw "fxc.exe not found: $fxc (set FXC)" }
$dir = Join-Path $PSScriptRoot '..\Pylon\Shaders' | Resolve-Path
$tmp = Join-Path ([IO.Path]::GetTempPath()) 'pylon-shaders'
New-Item -ItemType Directory -Force $tmp | Out-Null
$failed = 0
foreach ($f in Get-ChildItem $dir -Filter *.hlsl) {
    $id = $f.BaseName
    $lst = Join-Path $tmp "$id.lst"
    & $fxc /nologo /T ps_3_0 /E main /O3 /I $dir /Fo (Join-Path $dir "$id.ps") /Fc $lst $f.FullName
    if ($LASTEXITCODE -ne 0) { Write-Host "FAIL $id" -ForegroundColor Red; $failed++; continue }
    $line = Select-String -Path $lst -Pattern 'approximately (\d+) instruction slots used' | Select-Object -First 1
    $slots = if ($line) { [int]$line.Matches[0].Groups[1].Value } else { -1 }
    $size = (Get-Item (Join-Path $dir "$id.ps")).Length
    $note = if ($slots -gt 600) { '  WARNING: over budget (600)' } else { '' }
    Write-Host ("{0,-10} slots {1,4}  {2} bytes{3}" -f $id, $slots, $size, $note)
}
if ($failed) { exit 1 }
