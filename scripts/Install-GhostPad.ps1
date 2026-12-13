param(
    [string] $UserSid = ([Security.Principal.WindowsIdentity]::GetCurrent().User.Value),
    [string] $LogPath,
    [string] $BrokerPath
)
$ErrorActionPreference = 'Stop'
if ($LogPath) { Start-Transcript -LiteralPath $LogPath -Force }
$root = Split-Path $PSScriptRoot -Parent
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from elevated PowerShell. It installs the authorized local certificate/driver and GhostPad service.'
}
$null = New-Object Security.Principal.SecurityIdentifier($UserSid)
$publish = if ($BrokerPath) { [IO.Path]::GetFullPath($BrokerPath) } else { Join-Path $root 'artifacts\publish\Broker' }
if (-not (Test-Path (Join-Path $publish 'GhostPad.Broker.exe'))) { throw 'Run scripts\Build.ps1 first.' }
$destination = Join-Path $env:ProgramFiles 'GhostPad\Broker'
$exe = Join-Path $destination 'GhostPad.Broker.exe'
$binaryPath = '"' + $exe + '" --user-sid ' + $UserSid
$service = Get-Service -Name GhostPad -ErrorAction SilentlyContinue
if ($service) {
    $installed = Get-CimInstance Win32_Service -Filter "Name='GhostPad'"
    if ($installed.PathName -ne $binaryPath) { throw 'An existing GhostPad service has a different configuration. No changes were made.' }
    Stop-Service -Name GhostPad
}
New-Item -ItemType Directory -Force -Path $destination | Out-Null
if ($publish.TrimEnd('\') -ne $destination.TrimEnd('\')) {
    Copy-Item -Path (Join-Path $publish '*') -Destination $destination -Recurse -Force
}
& $exe --install-driver
if ($LASTEXITCODE -ne 0) { throw "Provider installation failed with exit code $LASTEXITCODE." }
if (-not $service) {
    New-Service -Name GhostPad -BinaryPathName $binaryPath -DisplayName GhostPad -StartupType Automatic `
        -Description 'GhostPad local virtual Xbox controller broker (experimental HIDMaestro provider).' | Out-Null
}
Start-Service -Name GhostPad
$running = Get-Service GhostPad
if ($running.Status -ne 'Running') { throw 'GhostPad service did not start.' }
Write-Output "GhostPad installed for Windows SID $UserSid. Service runs as LocalSystem because HIDMaestro device creation requires elevation."
if ($LogPath) { Stop-Transcript }
