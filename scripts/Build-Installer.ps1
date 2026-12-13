param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string] $Version,
    [string] $CompilerPath = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
)
$ErrorActionPreference = 'Stop'
$parsedVersion = [version] $Version
if ($parsedVersion.Major -gt 65535 -or $parsedVersion.Minor -gt 65535 -or $parsedVersion.Build -gt 65535) {
    throw 'Installer version components must be between 0 and 65535.'
}
$root = Split-Path $PSScriptRoot -Parent
foreach ($file in @(
    'artifacts\publish\Broker\GhostPad.Broker.exe',
    'artifacts\publish\Broker\HIDMaestro-LICENSE.txt',
    'artifacts\publish\Broker\HIDMaestro-THIRD-PARTY-NOTICES.txt',
    'artifacts\publish\Settings\GhostPad.Settings.exe',
    'artifacts\publish\Settings\GhostPad.Settings.pri',
    'artifacts\native-x64\Release\GhostPad.Native.dll',
    'artifacts\native-Win32\Release\GhostPad.Native.dll'
)) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $file))) { throw "Missing build output: $file. Run scripts\Build.ps1 first." }
}
if (-not (Test-Path -LiteralPath $CompilerPath)) { throw "Inno Setup compiler not found: $CompilerPath" }
& $CompilerPath "/DAppVersion=$Version" (Join-Path $root 'installer\GhostPad.iss')
if ($LASTEXITCODE -ne 0) { throw "Installer compilation failed with exit code $LASTEXITCODE." }
$installer = Join-Path $root "artifacts\installer\GhostPad-$Version-win-x64-Setup.exe"
if (-not (Test-Path -LiteralPath $installer)) { throw "Installer was not created: $installer" }
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $([IO.Path]::GetFileName($installer))" | Set-Content -LiteralPath "$installer.sha256" -Encoding ascii
Write-Output "Created $installer and SHA-256 checksum."
