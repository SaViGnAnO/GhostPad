$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$lock = Get-Content (Join-Path $root 'provider.lock.json') -Raw | ConvertFrom-Json
$deps = Join-Path $root '.deps'
$archive = Join-Path $deps "HIDMaestro-$($lock.version).zip"
$destination = Join-Path $deps 'provider'
New-Item -ItemType Directory -Force -Path $deps | Out-Null
if (-not (Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest -Uri $lock.release -OutFile $archive
}
$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
if ($hash -ne $lock.sha256) {
    throw "Provider archive SHA-256 mismatch. Remove the specific archive and restore again: $archive"
}
if (-not (Test-Path -LiteralPath $destination)) {
    Expand-Archive -LiteralPath $archive -DestinationPath $destination
}
Write-Output "Verified HIDMaestro $($lock.version) archive: $destination"
