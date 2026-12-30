#requires -Version 5.1
<#
.SYNOPSIS
    Installs the project-local .NET SDKs required by ScimKit into ./.dotnet.
.DESCRIPTION
    Installs .NET SDK 11.0.101 (build SDK, net11.0) and .NET SDK 10.0.405
    (net10.0 targeting/runtime pack). The system-wide .NET installation is not modified.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$installDir = Join-Path $PSScriptRoot '.dotnet'
$script = Join-Path $env:TEMP "dotnet-install-$([guid]::NewGuid()).ps1"

# Dev-only installer helper. Pin the official dotnet-install.ps1 to a commit and verify its SHA-256.
# This script is for local development; release CI uses actions/setup-dotnet with pinned action SHA.
$installerUrl = 'https://raw.githubusercontent.com/dotnet/install-scripts/ee83f9c42135205be4e0503bd472b6f99c9b7d51/src/dotnet-install.ps1'
$installerSha256 = '3bb07bc8025211836c1e4f9d3f6a044e55b1fb6eec518a6c78851d04e210442b'

try {
    Invoke-WebRequest -Uri $installerUrl -OutFile $script -UseBasicParsing
    $actualHash = (Get-FileHash -LiteralPath $script -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualHash -ne $installerSha256) {
        throw "Pinned dotnet-install.ps1 checksum mismatch: expected $installerSha256, got $actualHash."
    }
    & $script -Version '11.0.101' -InstallDir $installDir -NoPath
    if ($LASTEXITCODE -ne 0) { throw "Failed to install .NET SDK 11.0.101 (exit $LASTEXITCODE)." }
    & $script -Version '10.0.405' -InstallDir $installDir -NoPath
    if ($LASTEXITCODE -ne 0) { throw "Failed to install .NET SDK 10.0.405 (exit $LASTEXITCODE)." }
}
finally {
    if (Test-Path -LiteralPath $script) { Remove-Item -LiteralPath $script -Force }
}

Write-Host 'Installed SDKs:'
& (Join-Path $installDir 'dotnet.exe') --list-sdks
Write-Host ''
Write-Host 'Use .\.dotnet\dotnet.exe from the repository root (system dotnet may be older than 11).'
