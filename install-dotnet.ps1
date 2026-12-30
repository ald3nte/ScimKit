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

try {
    Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script -UseBasicParsing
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
