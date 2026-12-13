param(
    [string] $Version
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
[string[]] $versionArguments = @()
if ($Version) { $versionArguments = @("-p:Version=$Version") }
Push-Location $root
try {
    & "$PSScriptRoot\Restore-Provider.ps1"
    dotnet build GhostPad.slnx -c Release @versionArguments --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Managed build failed.' }
    dotnet test tests\GhostPad.Tests\GhostPad.Tests.csproj -c Release --no-build --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    foreach ($arch in @('x64', 'Win32')) {
        $folder = "artifacts\native-$arch"
        cmake -S native -B $folder -G 'Visual Studio 17 2022' -A $arch
        if ($LASTEXITCODE -ne 0) { throw "Native configure failed: $arch" }
        cmake --build $folder --config Release
        if ($LASTEXITCODE -ne 0) { throw "Native build failed: $arch" }
    }
    foreach ($project in @('Broker', 'Settings')) {
        dotnet publish "src\GhostPad.$project\GhostPad.$project.csproj" -c Release -r win-x64 --self-contained true -o "artifacts\publish\$project" @versionArguments --nologo
        if ($LASTEXITCODE -ne 0) { throw "Publish failed: $project" }
    }
    Copy-Item .deps\provider\LICENSE artifacts\publish\Broker\HIDMaestro-LICENSE.txt -Force
    Copy-Item .deps\provider\THIRD-PARTY-NOTICES.txt artifacts\publish\Broker\HIDMaestro-THIRD-PARTY-NOTICES.txt -Force
} finally { Pop-Location }
