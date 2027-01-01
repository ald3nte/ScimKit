[CmdletBinding()]
param(
    [string]$PackageDirectory
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($PackageDirectory)) {
    $PackageDirectory = Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..')).Path 'artifacts\packages'
}
$directory = [System.IO.Path]::GetFullPath($PackageDirectory)
if (-not (Test-Path -LiteralPath $directory)) {
    throw "Package directory not found: $directory"
}

$targetFrameworks = @('net10.0', 'net11.0')
$packages = @(
    @{ Id = 'ScimKit'; Assembly = 'ScimKit.dll'; Dependencies = @() },
    @{ Id = 'ScimKit.AspNetCore'; Assembly = 'ScimKit.AspNetCore.dll'; Dependencies = @('ScimKit') },
    @{ Id = 'ScimKit.EntityFrameworkCore'; Assembly = 'ScimKit.EntityFrameworkCore.dll'; Dependencies = @('ScimKit', 'Microsoft.EntityFrameworkCore', 'Microsoft.EntityFrameworkCore.Relational') },
    @{ Id = 'ScimKit.Testing'; Assembly = 'ScimKit.Testing.dll'; Dependencies = @('ScimKit', 'ScimKit.AspNetCore', 'Microsoft.AspNetCore.TestHost', 'Microsoft.AspNetCore.Mvc.Testing') }
)
$expectedRootAssets = @(
    'LICENSE.md',
    'licenses/LICENSE-SMALL-BUSINESS.md',
    'licenses/LICENSE-COMMERCIAL.md',
    'README.md',
    'icon.png',
    'THIRD-PARTY-NOTICES.md'
)
$expectedIds = @($packages | ForEach-Object { $_.Id })

try { [void][System.IO.Compression.ZipFile] }
catch {
    try { Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction Stop }
    catch { Add-Type -AssemblyName System.IO.Compression.ZipFile -ErrorAction Stop }
}

$allPackages = @(Get-ChildItem -LiteralPath $directory -File -Filter '*.nupkg')
$allSymbols = @(Get-ChildItem -LiteralPath $directory -File -Filter '*.snupkg')
if ($allPackages.Count -ne $packages.Count -or $allSymbols.Count -ne $packages.Count) {
    throw "Expected exactly 4 .nupkg and 4 .snupkg in $directory; found $($allPackages.Count) and $($allSymbols.Count)."
}

foreach ($package in $packages) {
    $idPattern = '^' + [regex]::Escape($package.Id) + '\.\d[^\\/]*\.nupkg$'
    $candidates = @($allPackages | Where-Object { $_.Name -match $idPattern })
    if ($candidates.Count -ne 1) {
        throw "Expected exactly one package for $($package.Id), found $($candidates.Count)."
    }
    $file = $candidates[0]
    $symbolPath = Join-Path $directory ($file.BaseName + '.snupkg')
    if (-not (Test-Path -LiteralPath $symbolPath)) {
        throw "Missing symbols package: $symbolPath"
    }

    $zip = [System.IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        $entries = @($zip.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
        $missing = @()
        foreach ($required in $expectedRootAssets) {
            if ($entries -notcontains $required) { $missing += $required }
        }
        foreach ($tfm in $targetFrameworks) {
            foreach ($fileName in @($package.Assembly, ($package.Assembly -replace '\.dll$', '.xml'))) {
                $entry = "lib/$tfm/$fileName"
                if ($entries -notcontains $entry) { $missing += $entry }
            }
        }
        if ($missing.Count -gt 0) {
            throw "Package $($package.Id) is missing expected files: $($missing -join ', ')"
        }

        $unexpected = @($entries | Where-Object { $_ -match '\.(user|suo|binlog)$' -or $_ -match '(^|/)(obj|bin|TestResults)/' })
        if ($unexpected.Count -gt 0) {
            throw "Package $($package.Id) contains unexpected files: $($unexpected -join ', ')"
        }

        $nuspec = $zip.Entries | Where-Object { $_.FullName -like '*.nuspec' } | Select-Object -First 1
        if ($null -eq $nuspec) { throw "Package $($package.Id) has no .nuspec." }
        $reader = New-Object System.IO.StreamReader($nuspec.Open())
        try { $nuspecText = $reader.ReadToEnd() } finally { $reader.Dispose() }

        if ($nuspecText -notmatch '<license type="file">LICENSE\.md</license>') {
            throw "Package $($package.Id) nuspec does not declare LICENSE.md as license file."
        }
        if ($nuspecText -notmatch '<readme>README\.md</readme>') {
            throw "Package $($package.Id) nuspec does not declare README.md."
        }
        if ($nuspecText -notmatch '<icon>icon\.png</icon>') {
            throw "Package $($package.Id) nuspec does not declare icon.png."
        }
        if ($nuspecText -notmatch '<requireLicenseAcceptance>true</requireLicenseAcceptance>') {
            throw "Package $($package.Id) nuspec does not require license acceptance."
        }
        if ($nuspecText -notmatch '<projectUrl>https://scimkit\.codeblinders\.dev/?</projectUrl>') {
            throw "Package $($package.Id) nuspec has an unexpected or missing projectUrl."
        }
        if ($nuspecText -notmatch '<repository[^>]*url="https://github\.com/ald3nte/ScimKit"') {
            throw "Package $($package.Id) nuspec has an unexpected or missing repository URL."
        }
        if ($nuspecText -notmatch '<releaseNotes>[^<]+</releaseNotes>') {
            throw "Package $($package.Id) nuspec does not declare releaseNotes."
        }

        foreach ($tfm in $targetFrameworks) {
            $groupPattern = '<group\s+targetFramework="' + [regex]::Escape($tfm) + '"\s*(?:/>|>(?<body>.*?)</group>)'
            $groupMatch = [regex]::Match($nuspecText, $groupPattern, [System.Text.RegularExpressions.RegexOptions]::Singleline)
            if (-not $groupMatch.Success) {
                throw "Package $($package.Id) nuspec is missing dependency group for $tfm."
            }
            foreach ($dependencyId in $package.Dependencies) {
                $dependencyPattern = '<dependency id="' + [regex]::Escape($dependencyId) + '"'
                if (-not [regex]::IsMatch($groupMatch.Groups['body'].Value, $dependencyPattern)) {
                    throw "Package $($package.Id) nuspec dependency group for $tfm does not declare $dependencyId."
                }
            }
        }
        if ($nuspecText -notmatch '<licenseUrl>https://aka\.ms/deprecateLicenseUrl</licenseUrl>') {
            throw "Package $($package.Id) nuspec has an unexpected or missing legacy licenseUrl placeholder."
        }

        $symbolZip = [System.IO.Compression.ZipFile]::OpenRead($symbolPath)
        try {
            $symbolEntries = @($symbolZip.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
            foreach ($tfm in $targetFrameworks) {
                $pdb = "lib/$tfm/$($package.Assembly -replace '\.dll$', '.pdb')"
                if ($symbolEntries -notcontains $pdb) {
                    throw "Symbols package $($package.Id) is missing $pdb."
                }
            }
        }
        finally { $symbolZip.Dispose() }

        Write-Host "OK $($package.Id): $($entries.Count) files, license/readme/icon/XML/symbols/metadata verified."
    }
    finally { $zip.Dispose() }
}

Write-Host 'All 4 packages and 4 symbol packages verified.'
