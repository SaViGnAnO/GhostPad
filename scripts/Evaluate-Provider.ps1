$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$log = Join-Path $root 'artifacts\provider-evaluation.log'
New-Item -ItemType Directory -Force -Path (Split-Path $log -Parent) | Out-Null
Start-Transcript -LiteralPath $log -Force
try {
    $probe = Join-Path $root 'tools\GhostPad.Probe\bin\Release\net10.0-windows10.0.26100.0\GhostPad.Probe.exe'
    if (-not (Test-Path $probe)) { throw 'Build the probe first.' }
    & $probe --provider --install
    if ($LASTEXITCODE -ne 0) { throw "Provider/XInput evaluation failed with exit code $LASTEXITCODE." }
    & $probe --multi
    if ($LASTEXITCODE -ne 0) { throw 'Four-controller evaluation failed.' }
    & $probe --inventory
    if ($LASTEXITCODE -ne 0) { throw 'Post-cleanup inventory failed.' }
} finally { Stop-Transcript }
