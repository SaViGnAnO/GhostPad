param(
    [Parameter(Mandatory)]
    [ValidateSet('Stop', 'Uninstall')]
    [string] $Action,
    [Parameter(Mandatory)]
    [string] $BrokerPath,
    [string] $UserSid
)
$ErrorActionPreference = 'Stop'
if ($Action -eq 'Stop') {
    $null = New-Object Security.Principal.SecurityIdentifier($UserSid)
}
$installed = Get-CimInstance Win32_Service -Filter "Name='GhostPad'"
if (-not $installed) { return }
$exe = Join-Path ([IO.Path]::GetFullPath($BrokerPath)) 'GhostPad.Broker.exe'
$prefix = '"' + $exe + '" --user-sid '
if (-not $installed.PathName.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The existing GhostPad service belongs to a different installation. No changes were made.'
}
if ($Action -eq 'Stop' -and $installed.PathName -ne ($prefix + $UserSid)) {
    throw 'The existing GhostPad service authorizes a different SID. No changes were made.'
}
$service = Get-Service -Name GhostPad
if ($service.Status -ne 'Stopped') {
    Stop-Service -Name GhostPad
    $service.WaitForStatus([ServiceProcess.ServiceControllerStatus]::Stopped, [TimeSpan]::FromSeconds(30))
}
if ($Action -eq 'Uninstall') {
    & "$env:SystemRoot\System32\sc.exe" delete GhostPad
    if ($LASTEXITCODE -ne 0) { throw "Service removal failed with exit code $LASTEXITCODE." }
}
