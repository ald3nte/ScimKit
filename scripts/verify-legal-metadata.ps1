[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
function Read-Text([string]$relativePath) {
    $path = Join-Path $root $relativePath
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing file: $relativePath" }
    return [System.IO.File]::ReadAllText($path, (New-Object System.Text.UTF8Encoding($false)))
}
function Get-Sha256Lower([string]$relativePath) {
    $path = Join-Path $root $relativePath
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([System.IO.File]::ReadAllBytes($path))
        return (-join ($bytes | ForEach-Object { $_.ToString('x2') }))
    }
    finally { $sha.Dispose() }
}
function Assert-Match([string]$text, [string]$pattern, [string]$label) {
    $m = [regex]::Match($text, $pattern)
    if (-not $m.Success) { throw "Could not find $label." }
    return $m.Groups[1].Value.Trim()
}

$config = Read-Text 'site/assets/config.js'
$termsVersion = Assert-Match $config 'termsVersion:\s*"([^"]+)"' 'termsVersion in config.js'
$licenseVersion = Assert-Match $config 'licenseVersion:\s*"([^"]+)"' 'licenseVersion in config.js'
$termsHash = Assert-Match $config 'termsHash:\s*"([^"]+)"' 'termsHash in config.js'
$licenseHash = Assert-Match $config 'licenseHash:\s*"([^"]+)"' 'licenseHash in config.js'

if ($termsVersion -ne $licenseVersion) { throw "termsVersion ($termsVersion) and licenseVersion ($licenseVersion) differ." }
$expectedDate = $termsVersion

$terms = Read-Text 'site/terms.html'
$termsHeading = Assert-Match $terms '<p class="lead">Version ([0-9]{4}-[0-9]{2}-[0-9]{2})' 'terms.html version heading'
$termsCurrent = Assert-Match $terms 'Current version: ([0-9]{4}-[0-9]{2}-[0-9]{2})' 'terms.html current version'
if ($termsHeading -ne $expectedDate -or $termsCurrent -ne $expectedDate) { throw "terms.html dates ($termsHeading/$termsCurrent) do not match config ($expectedDate)." }

$commercial = Read-Text 'LICENSE-COMMERCIAL.md'
$commercialVersion = Assert-Match $commercial 'License version: ([0-9]{4}-[0-9]{2}-[0-9]{2})' 'LICENSE-COMMERCIAL.md version'
if ($commercialVersion -ne $expectedDate) { throw "LICENSE-COMMERCIAL.md version ($commercialVersion) does not match config ($expectedDate)." }

$checkout = Read-Text 'site/checkout.html'
if ($checkout -notmatch ("version " + [regex]::Escape($expectedDate))) { throw "checkout.html does not show version $expectedDate." }
if ($checkout -notmatch ("Commercial License \(version " + [regex]::Escape($expectedDate) + "\)")) { throw "checkout.html does not show the Commercial License version $expectedDate." }

foreach ($workerConfig in 'infra/paddle-worker/wrangler.toml', 'infra/paddle-worker/wrangler.sandbox.toml') {
    $worker = Read-Text $workerConfig
    $workerTerms = Assert-Match $worker 'TERMS_VERSION = "([^"]+)"' "$workerConfig TERMS_VERSION"
    $workerLicense = Assert-Match $worker 'LICENSE_VERSION = "([^"]+)"' "$workerConfig LICENSE_VERSION"
    if ($workerTerms -ne $expectedDate -or $workerLicense -ne $expectedDate) { throw "$workerConfig versions ($workerTerms/$workerLicense) do not match config ($expectedDate)." }
}

$actualTermsHash = Get-Sha256Lower 'site/terms.html'
$actualLicenseHash = Get-Sha256Lower 'LICENSE-COMMERCIAL.md'
if ($termsHash -ne $actualTermsHash) { throw "termsHash in config.js is stale. Expected $actualTermsHash, found $termsHash. Run scripts/update-legal-hashes.ps1." }
if ($licenseHash -ne $actualLicenseHash) { throw "licenseHash in config.js is stale. Expected $actualLicenseHash, found $licenseHash. Run scripts/update-legal-hashes.ps1." }

if (-not (Test-Path -LiteralPath (Join-Path $root 'LICENSE-SMALL-BUSINESS.md'))) { throw 'Missing LICENSE-SMALL-BUSINESS.md.' }
if (Test-Path -LiteralPath (Join-Path $root 'LICENSE-COMMUNITY.md')) { throw 'Legacy LICENSE-COMMUNITY.md must not be present in the current tree.' }
$props = Read-Text 'Directory.Build.props'
if ($props -notmatch 'LICENSE-SMALL-BUSINESS\.md') { throw 'Directory.Build.props does not pack LICENSE-SMALL-BUSINESS.md.' }
if ($props -match 'LICENSE-COMMUNITY\.md') { throw 'Directory.Build.props still references LICENSE-COMMUNITY.md.' }
$verifyPackages = Read-Text 'scripts/verify-packages.ps1'
if ($verifyPackages -notmatch 'licenses/LICENSE-SMALL-BUSINESS\.md') { throw 'verify-packages.ps1 does not expect LICENSE-SMALL-BUSINESS.md.' }

Write-Host "OK legal metadata: terms/license version $expectedDate, hashes match config.js, worker/checkout/package references consistent."
