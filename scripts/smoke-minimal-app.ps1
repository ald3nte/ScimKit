#requires -Version 5.1
# Smoke test for samples/ScimKit.MinimalApp. Windows PowerShell 5.1 compatible.
param(
    [string]$Dotnet = '',
    [string]$Framework = 'net11.0'
)
$ErrorActionPreference = 'Stop'

$script:passCount = 0
$script:failures = New-Object 'System.Collections.Generic.List[string]'
$script:curlExe = $null
$script:curlConfigFile = $null
$script:curlErrorTextFile = $null
$script:requestBodyFile = $null
$script:responseBodyFile = $null
$script:responseHeaderFile = $null

function Add-Failure {
    param([string]$Message)
    $script:failures.Add($Message)
    Write-Host ("FAIL " + $Message)
}

function Assert-Check {
    param([bool]$Condition, [string]$Message)
    if ($Condition) {
        $script:passCount++
        Write-Host ("PASS " + $Message)
    } else {
        Add-Failure $Message
    }
}

function Convert-ToCurlPath {
    param([string]$Path)
    return ($Path -replace '\\', '/')
}

function ConvertTo-CurlConfigString {
    param([string]$Value)
    $escaped = $Value.Replace('\', '\\').Replace('"', '\"')
    return '"' + $escaped + '"'
}

function Get-FreeTcpPort {
    $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try {
        $endpoint = [System.Net.IPEndPoint]$listener.LocalEndpoint
        return $endpoint.Port
    } finally {
        $listener.Stop()
    }
}

function New-RandomToken {
    $bytes = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
    } finally {
        $rng.Dispose()
    }
    return ([BitConverter]::ToString($bytes) -replace '-', '').ToLowerInvariant()
}

function Invoke-SmokeRequest {
    param(
        [Parameter(Mandatory = $true)][string]$Method,
        [Parameter(Mandatory = $true)][string]$Url,
        [hashtable]$Headers = @{},
        [string]$Body = $null,
        [switch]$HasBody
    )

    $lines = New-Object 'System.Collections.Generic.List[string]'
    $lines.Add('silent')
    $lines.Add('show-error')
    $lines.Add('request = ' + (ConvertTo-CurlConfigString $Method))
    $lines.Add('url = ' + (ConvertTo-CurlConfigString $Url))
    foreach ($key in $Headers.Keys) {
        $value = $Headers[$key]
        if ($null -ne $value) {
            $lines.Add('header = ' + (ConvertTo-CurlConfigString ($key + ': ' + [string]$value)))
        }
    }
    if ($HasBody) {
        $utf8 = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($script:requestBodyFile, [string]$Body, $utf8)
        $lines.Add('data-binary = ' + (ConvertTo-CurlConfigString ('@' + (Convert-ToCurlPath $script:requestBodyFile))))
    }
    $lines.Add('output = ' + (ConvertTo-CurlConfigString (Convert-ToCurlPath $script:responseBodyFile)))
    $lines.Add('dump-header = ' + (ConvertTo-CurlConfigString (Convert-ToCurlPath $script:responseHeaderFile)))
    $lines.Add('stderr = ' + (ConvertTo-CurlConfigString (Convert-ToCurlPath $script:curlErrorTextFile)))
    $lines.Add('write-out = ' + (ConvertTo-CurlConfigString '%{http_code}'))

    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($script:curlConfigFile, ($lines -join "`n"), $utf8)
    Remove-Item -LiteralPath $script:responseBodyFile, $script:responseHeaderFile, $script:curlErrorTextFile -ErrorAction SilentlyContinue

    $stdout = & $script:curlExe --config $script:curlConfigFile
    $curlExit = $LASTEXITCODE
    if ($curlExit -ne 0) {
        $errText = ''
        if (Test-Path -LiteralPath $script:curlErrorTextFile) {
            $errText = [System.IO.File]::ReadAllText($script:curlErrorTextFile)
        }
        throw "curl failed with exit code $curlExit for $Method $Url. $errText"
    }

    $statusText = ''
    if ($null -ne $stdout) {
        $parts = New-Object 'System.Collections.Generic.List[string]'
        foreach ($item in @($stdout)) {
            $parts.Add([string]$item)
        }
        $statusText = ($parts -join '').Trim()
    }
    $status = 0
    if ($statusText -notmatch '^\d+$') {
        throw "curl returned unexpected HTTP status '$statusText' for $Method $Url."
    }
    $status = [int]$statusText

    $responseBody = ''
    if (Test-Path -LiteralPath $script:responseBodyFile) {
        $responseBody = [System.IO.File]::ReadAllText($script:responseBodyFile, [System.Text.Encoding]::UTF8)
    }

    $responseHeaders = @{}
    if (Test-Path -LiteralPath $script:responseHeaderFile) {
        $rawHeaders = [System.IO.File]::ReadAllText($script:responseHeaderFile, [System.Text.Encoding]::UTF8)
        if (-not [string]::IsNullOrWhiteSpace($rawHeaders)) {
            $blocks = [System.Text.RegularExpressions.Regex]::Split($rawHeaders.Trim(), '(?:\r?\n){2,}')
            $block = ''
            for ($index = $blocks.Length - 1; $index -ge 0; $index--) {
                if (-not [string]::IsNullOrWhiteSpace($blocks[$index])) {
                    $block = $blocks[$index]
                    break
                }
            }
            foreach ($line in ($block -split "\r?\n")) {
                if ([string]::IsNullOrWhiteSpace($line)) {
                    continue
                }
                $colon = $line.IndexOf(':')
                if ($colon -le 0) {
                    continue
                }
                $name = $line.Substring(0, $colon).Trim().ToLowerInvariant()
                $value = $line.Substring($colon + 1).Trim()
                if ($responseHeaders.ContainsKey($name)) {
                    $responseHeaders[$name] = [string]$responseHeaders[$name] + ', ' + $value
                } else {
                    $responseHeaders[$name] = $value
                }
            }
        }
    }

    return [pscustomobject]@{
        Status = $status
        Body = $responseBody
        Headers = $responseHeaders
    }
}

function ConvertFrom-JsonSafe {
    param([string]$Text)
    if ([string]::IsNullOrWhiteSpace($Text)) {
        return $null
    }
    try {
        return ($Text | ConvertFrom-Json)
    } catch {
        return $null
    }
}

function Get-JsonValue {
    param($Object, [string]$Name, $Default = $null)
    if ($null -eq $Object) {
        return $Default
    }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) {
        return $Default
    }
    if ($null -eq $property.Value) {
        return $Default
    }
    return $property.Value
}

function Get-HeaderValue {
    param($Headers, [string]$Name)
    if ($null -eq $Headers) {
        return ''
    }
    $key = $Name.ToLowerInvariant()
    if ($Headers.ContainsKey($key)) {
        return [string]$Headers[$key]
    }
    return ''
}

function New-PatchJson {
    param([string]$Operations)
    return '{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[' + $Operations + ']}'
}

function Stop-AppProcess {
    param($Process)
    if ($null -eq $Process) {
        return
    }
    try {
        if (-not $Process.HasExited) {
            $Process.Kill()
            [void]$Process.WaitForExit(5000)
        }
    } catch {
    }
    try {
        $Process.Dispose()
    } catch {
    }
}

function Wait-ForHealth {
    param($Process, [string]$BaseUrl, [int]$TimeoutSeconds = 30)
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if ($Process.HasExited) {
            return $false
        }
        try {
            $probe = Invoke-SmokeRequest -Method 'GET' -Url ($BaseUrl + '/healthz')
            if ($probe.Status -eq 200 -and $probe.Body.Trim() -eq 'ok') {
                return $true
            }
        } catch {
        }
        Start-Sleep -Milliseconds 300
    }
    return $false
}

$script:demoTokens = @(
    'demo-entra-token-change-me-0001',
    'demo-okta-token-change-me-0002',
    'demo-google-token-change-me-0003'
)

function Assert-GuardRejected {
    param(
        [string]$Label,
        $Process,
        [string]$StderrPath,
        [int]$ProbePort = 0,
        [int]$TimeoutMilliseconds = 15000
    )
    $exited = $Process.WaitForExit($TimeoutMilliseconds)
    $served = $false
    if (-not $exited) {
        if ($ProbePort -gt 0) {
            try {
                $probe = Invoke-SmokeRequest -Method 'GET' -Url ('http://127.0.0.1:' + $ProbePort + '/healthz')
                if ($probe.Status -eq 200) {
                    $served = $true
                }
            } catch {
            }
        }
        Stop-AppProcess $Process
    }
    Assert-Check ($exited -and -not $served) ($Label + ' exits before serving')
    if ($exited -and -not $served) {
        $exitCode = $Process.ExitCode
        $nonZero = ($null -ne $exitCode -and ([int]$exitCode) -ne 0)
        Assert-Check $nonZero ($Label + ' exits non-zero (exit code ' + $exitCode + ')')
    } else {
        Add-Failure ($Label + ' exits non-zero')
    }
    $errText = ''
    if (Test-Path -LiteralPath $StderrPath) {
        $errText = [System.IO.File]::ReadAllText($StderrPath)
    }
    Assert-Check ($errText -match 'demo') ($Label + ' stderr mentions the demo-token guard')
    $leaked = $false
    foreach ($demoToken in $script:demoTokens) {
        if ($errText.Contains($demoToken)) {
            $leaked = $true
        }
    }
    Assert-Check (-not $leaked) ($Label + ' stderr does not contain any literal demo token')
    if ($exited) {
        Stop-AppProcess $Process
    }
}

function Get-DistinctFreePorts {
    param([int]$Count)
    $ports = New-Object 'System.Collections.Generic.List[int]'
    while ($ports.Count -lt $Count) {
        $candidate = Get-FreeTcpPort
        if (-not $ports.Contains($candidate)) {
            $ports.Add($candidate)
        }
    }
    return $ports.ToArray()
}

function Clear-SmokeEnvironment {
    foreach ($name in $envNames) {
        Remove-Item -Path ('Env:' + $name) -ErrorAction SilentlyContinue
    }
}

function Write-Utf8NoBom {
    param([string]$Path, [string]$Content)
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $Content, $utf8)
}

function Read-SharedText {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) {
        return ''
    }
    $stream = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    try {
        $reader = New-Object System.IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
        try {
            return $reader.ReadToEnd()
        } finally {
            $reader.Dispose()
        }
    } finally {
        $stream.Dispose()
    }
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($Dotnet)) {
    $dotnet = Join-Path $repoRoot '.dotnet\dotnet.exe'
}
else {
    $dotnetCommand = Get-Command $Dotnet -ErrorAction SilentlyContinue
    $dotnet = if ($null -ne $dotnetCommand) { $dotnetCommand.Source } else { $Dotnet }
}
if ([string]::IsNullOrWhiteSpace($Framework)) {
    Write-Host 'FAIL Framework must not be empty.'
    exit 1
}
$projectDir = Join-Path $repoRoot 'samples\ScimKit.MinimalApp'
$projectFile = Join-Path $projectDir 'ScimKit.MinimalApp.csproj'
$dllPath = Join-Path $projectDir ("bin\Release\" + $Framework + "\ScimKit.MinimalApp.dll")
$curlCommand = Get-Command curl.exe -ErrorAction SilentlyContinue

if (-not (Test-Path -LiteralPath $dotnet)) {
    Write-Host ("FAIL Required .NET host not found at " + $dotnet)
    exit 1
}
if ($null -eq $curlCommand) {
    Write-Host 'FAIL curl.exe was not found on PATH.'
    exit 1
}
$script:curlExe = $curlCommand.Source

$tmpDir = Join-Path $env:TEMP ('scimkit-minimal-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null

$script:curlConfigFile = Join-Path $tmpDir 'request.curlcfg'
$script:curlErrorTextFile = Join-Path $tmpDir 'curl-stderr.log'
$script:requestBodyFile = Join-Path $tmpDir 'request.json'
$script:responseBodyFile = Join-Path $tmpDir 'response.body'
$script:responseHeaderFile = Join-Path $tmpDir 'response.headers'
$buildLog = Join-Path $tmpDir 'build.log'

$envNames = @(
    'Scim__DatabasePath',
    'Scim__TrustForwardedHeaders',
    'Scim__Tenants__0__Tokens__0',
    'Scim__Tenants__1__Tokens__0',
    'Scim__Tenants__2__Tokens__0',
    'Kestrel__Endpoints__Http__Url',
    'HTTP_PORTS',
    'HTTPS_PORTS',
    'ASPNETCORE_HTTP_PORTS',
    'ASPNETCORE_HTTPS_PORTS',
    'ASPNETCORE_URLS',
    'Urls'
)
$savedEnv = @{}
foreach ($name in $envNames) {
    $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}

$firstProc = $null
$guardProc = $null
$demoProc = $null
$rejectProc = $null
$fatalError = $false

try {
    Write-Host ("Building ScimKit.MinimalApp (Release, " + $Framework + ")...")
    & $dotnet build $projectFile -c Release -f $Framework --nologo *> $buildLog
    if ($LASTEXITCODE -ne 0) {
        if (Test-Path -LiteralPath $buildLog) {
            Get-Content -LiteralPath $buildLog
        }
        Write-Host 'FAIL dotnet build failed.'
        exit 1
    }
    if (-not (Test-Path -LiteralPath $dllPath)) {
        Write-Host ("FAIL Built application DLL not found at " + $dllPath)
        exit 1
    }

    $port = Get-FreeTcpPort
    $baseUrl = 'http://127.0.0.1:' + $port
    $scimBase = $baseUrl + '/scim/v2'
    $dbPath = Join-Path $tmpDir 'smoke.db'

    $tokenEntra = New-RandomToken
    $tokenOkta = New-RandomToken
    $tokenGoogle = New-RandomToken

    $env:Scim__DatabasePath = $dbPath
    $env:Scim__TrustForwardedHeaders = 'true'
    $env:Scim__Tenants__0__Tokens__0 = $tokenEntra
    $env:Scim__Tenants__1__Tokens__0 = $tokenOkta
    $env:Scim__Tenants__2__Tokens__0 = $tokenGoogle

    $appOut = Join-Path $tmpDir 'app-stdout.log'
    $appErr = Join-Path $tmpDir 'app-stderr.log'
    $firstArgs = '"' + $dllPath + '" --urls ' + $baseUrl
    $firstProc = Start-Process -FilePath $dotnet -ArgumentList $firstArgs -WorkingDirectory $projectDir -RedirectStandardOutput $appOut -RedirectStandardError $appErr -PassThru -NoNewWindow
    $firstHandle = $firstProc.Handle

    $healthy = $false
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        if ($firstProc.HasExited) {
            break
        }
        try {
            $probe = Invoke-SmokeRequest -Method 'GET' -Url ($baseUrl + '/healthz')
            if ($probe.Status -eq 200 -and $probe.Body.Trim() -eq 'ok') {
                $healthy = $true
                break
            }
        } catch {
        }
        Start-Sleep -Milliseconds 300
    }
    if (-not $healthy) {
        Write-Host 'FAIL Application did not become healthy within 30 seconds.'
        Stop-AppProcess $firstProc
        $firstProc = $null
        if (Test-Path -LiteralPath $appOut) {
            Get-Content -LiteralPath $appOut -Tail 40
        }
        if (Test-Path -LiteralPath $appErr) {
            Get-Content -LiteralPath $appErr -Tail 40
        }
        $fatalError = $true
        throw 'The application failed to start or did not become healthy.'
    }

    Write-Host ("PASS Application started on " + $baseUrl)

    # Baseline endpoints and authentication.
    $health = Invoke-SmokeRequest -Method 'GET' -Url ($baseUrl + '/healthz')
    Assert-Check ($health.Status -eq 200) ("GET /healthz returns 200 (got " + $health.Status + ")")
    Assert-Check ($health.Body.Trim() -eq 'ok') ("GET /healthz body is 'ok' (got '" + $health.Body.Trim() + "')")

    $ready = Invoke-SmokeRequest -Method 'GET' -Url ($baseUrl + '/readyz')
    Assert-Check ($ready.Status -eq 200) ("GET /readyz returns 200 (got " + $ready.Status + ")")
    Assert-Check ($ready.Body.Trim() -eq 'ready') ("GET /readyz body is 'ready' (got '" + $ready.Body.Trim() + "')")

    $rootResp = Invoke-SmokeRequest -Method 'GET' -Url ($baseUrl + '/')
    Assert-Check ($rootResp.Status -eq 200) ("GET / returns 200 (got " + $rootResp.Status + ")")
    Assert-Check ($rootResp.Body.Contains('/scim/v2')) 'GET / mentions /scim/v2'
    $rootLeaksToken = $rootResp.Body.Contains($tokenEntra) -or $rootResp.Body.Contains($tokenOkta) -or $rootResp.Body.Contains($tokenGoogle)
    Assert-Check (-not $rootLeaksToken) 'GET / does not expose bearer tokens'

    $noAuth = Invoke-SmokeRequest -Method 'GET' -Url ($scimBase + '/Users')
    Assert-Check ($noAuth.Status -eq 401) ("GET /scim/v2/Users without token returns 401 (got " + $noAuth.Status + ")")
    Assert-Check ((Get-HeaderValue $noAuth.Headers 'www-authenticate') -match 'Bearer') '401 without token includes WWW-Authenticate Bearer'

    $wrongAuthHeaders = @{ Authorization = 'Bearer wrong-token-0123456789abcdef' }
    $wrongAuth = Invoke-SmokeRequest -Method 'GET' -Url ($scimBase + '/Users') -Headers $wrongAuthHeaders
    Assert-Check ($wrongAuth.Status -eq 401) ("GET /scim/v2/Users with wrong token returns 401 (got " + $wrongAuth.Status + ")")
    Assert-Check ((Get-HeaderValue $wrongAuth.Headers 'www-authenticate') -match 'Bearer') '401 with wrong token includes WWW-Authenticate Bearer'

    $entraAuth = @{ Authorization = 'Bearer ' + $tokenEntra }
    $bulk = Invoke-SmokeRequest -Method 'GET' -Url ($scimBase + '/Bulk') -Headers $entraAuth
    Assert-Check ($bulk.Status -eq 501) ("GET /scim/v2/Bulk returns 501 (got " + $bulk.Status + ")")

    # Tenant setup.
    $tenants = @(
        [pscustomobject]@{ Id = 'entra-local'; Token = $tokenEntra; Dialect = 'Entra' },
        [pscustomobject]@{ Id = 'okta-local'; Token = $tokenOkta; Dialect = 'Okta' },
        [pscustomobject]@{ Id = 'google-local'; Token = $tokenGoogle; Dialect = 'Google' }
    )
    $suffix = [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $sharedUserName = 'smoke-' + $suffix + '@example.com'
    $states = @{}

    Write-Host '--- Create and query users for all three tenants ---'
    foreach ($tenant in $tenants) {
        $tenantId = $tenant.Id
        $auth = @{ Authorization = 'Bearer ' + $tenant.Token }
        $jsonHeaders = @{ Authorization = 'Bearer ' + $tenant.Token; 'Content-Type' = 'application/scim+json' }
        $externalId = 'smoke-ext-' + $tenantId + '-' + $suffix

        $createBody = '{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"' + $sharedUserName + '","externalId":"' + $externalId + '","displayName":"Smoke User ' + $tenantId + '","active":true,"name":{"givenName":"Smoke","familyName":"User"},"emails":[{"value":"' + $sharedUserName + '","type":"work","primary":true}]}'
        $create = Invoke-SmokeRequest -Method 'POST' -Url ($scimBase + '/Users') -Headers $jsonHeaders -Body $createBody -HasBody
        $created = ConvertFrom-JsonSafe $create.Body
        $userId = [string](Get-JsonValue $created 'id' '')
        $location = Get-HeaderValue $create.Headers 'location'
        $etag = Get-HeaderValue $create.Headers 'etag'

        Assert-Check ($create.Status -eq 201) ("[" + $tenantId + "] POST /Users returns 201 (got " + $create.Status + ")")
        Assert-Check (-not [string]::IsNullOrEmpty($userId)) ("[" + $tenantId + "] POST /Users returns an id")
        Assert-Check ($location.StartsWith($scimBase + '/Users/')) ("[" + $tenantId + "] POST /Users Location points at /scim/v2/Users/")
        Assert-Check (-not [string]::IsNullOrEmpty($etag)) ("[" + $tenantId + "] POST /Users returns ETag")
        Assert-Check ((Get-JsonValue $created 'userName' '') -eq $sharedUserName) ("[" + $tenantId + "] POST /Users returns userName")

        $duplicateBody = '{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"' + $sharedUserName + '","displayName":"Duplicate","active":true}'
        $duplicate = Invoke-SmokeRequest -Method 'POST' -Url ($scimBase + '/Users') -Headers $jsonHeaders -Body $duplicateBody -HasBody
        $duplicateParsed = ConvertFrom-JsonSafe $duplicate.Body
        Assert-Check ($duplicate.Status -eq 409) ("[" + $tenantId + "] duplicate userName returns 409 (got " + $duplicate.Status + ")")
        Assert-Check ((Get-JsonValue $duplicateParsed 'scimType' '') -eq 'uniqueness') ("[" + $tenantId + "] duplicate userName has scimType uniqueness")

        $filterUserName = [System.Uri]::EscapeDataString('userName eq "' + $sharedUserName + '"')
        $listByName = Invoke-SmokeRequest -Method 'GET' -Url ($scimBase + '/Users?filter=' + $filterUserName) -Headers $auth
        $listByNameParsed = ConvertFrom-JsonSafe $listByName.Body
        $byNameResources = @()
        $byNameRaw = Get-JsonValue $listByNameParsed 'Resources' $null
        if ($null -ne $byNameRaw) {
            $byNameResources = @($byNameRaw)
        }
        Assert-Check ($listByName.Status -eq 200) ("[" + $tenantId + "] GET /Users?filter=userName returns 200 (got " + $listByName.Status + ")")
        Assert-Check ((Get-JsonValue $listByNameParsed 'totalResults' -1) -eq 1) ("[" + $tenantId + "] userName filter totalResults is 1")
        Assert-Check ($byNameResources.Count -eq 1 -and ([string](Get-JsonValue $byNameResources[0] 'id' '')) -eq $userId) ("[" + $tenantId + "] userName filter returns created user")

        $filterExternalId = [System.Uri]::EscapeDataString('externalId eq "' + $externalId + '"')
        $listByExternal = Invoke-SmokeRequest -Method 'GET' -Url ($scimBase + '/Users?filter=' + $filterExternalId) -Headers $auth
        $listByExternalParsed = ConvertFrom-JsonSafe $listByExternal.Body
        $byExternalResources = @()
        $byExternalRaw = Get-JsonValue $listByExternalParsed 'Resources' $null
        if ($null -ne $byExternalRaw) {
            $byExternalResources = @($byExternalRaw)
        }
        Assert-Check ($listByExternal.Status -eq 200) ("[" + $tenantId + "] GET /Users?filter=externalId returns 200 (got " + $listByExternal.Status + ")")
        Assert-Check ((Get-JsonValue $listByExternalParsed 'totalResults' -1) -eq 1) ("[" + $tenantId + "] externalId filter totalResults is 1")
        Assert-Check ($byExternalResources.Count -eq 1 -and ([string](Get-JsonValue $byExternalResources[0] 'id' '')) -eq $userId) ("[" + $tenantId + "] externalId filter returns created user")

        $states[$tenantId] = [pscustomobject]@{
            Id = $userId
            ExternalId = $externalId
            ETag = $etag
            GroupId = ''
            GroupETag = ''
        }
    }

    Write-Host '--- Tenant isolation ---'
    $idEntra = $states['entra-local'].Id
    $idOkta = $states['okta-local'].Id
    $idGoogle = $states['google-local'].Id
    $distinctIds = @($idEntra, $idOkta, $idGoogle) | Select-Object -Unique
    Assert-Check ($distinctIds.Count -eq 3) 'Same userName across three tenants yields three distinct user IDs'

    $oktaAuth = @{ Authorization = 'Bearer ' + $tokenOkta }
    $googleAuth = @{ Authorization = 'Bearer ' + $tokenGoogle }
    $crossOne = Invoke-SmokeRequest -Method 'GET' -Url ($scimBase + '/Users/' + $idOkta) -Headers $entraAuth
    Assert-Check ($crossOne.Status -eq 404) ("Tenant entra-local cannot GET okta-local user (got " + $crossOne.Status + ")")
    $crossTwo = Invoke-SmokeRequest -Method 'GET' -Url ($scimBase + '/Users/' + $idGoogle) -Headers $oktaAuth
    Assert-Check ($crossTwo.Status -eq 404) ("Tenant okta-local cannot GET google-local user (got " + $crossTwo.Status + ")")
    $crossThree = Invoke-SmokeRequest -Method 'GET' -Url ($scimBase + '/Users/' + $idEntra) -Headers $googleAuth
    Assert-Check ($crossThree.Status -eq 404) ("Tenant google-local cannot GET entra-local user (got " + $crossThree.Status + ")")

    Write-Host '--- Per-tenant lifecycle, groups and cleanup ---'
    foreach ($tenant in $tenants) {
        $tenantId = $tenant.Id
        $state = $states[$tenantId]
        $auth = @{ Authorization = 'Bearer ' + $tenant.Token }
        $jsonHeaders = @{ Authorization = 'Bearer ' + $tenant.Token; 'Content-Type' = 'application/scim+json' }
        $userUrl = $scimBase + '/Users/' + $state.Id
        $externalId = $state.ExternalId

        if ($tenant.Dialect -eq 'Entra') {
            $patchBody = New-PatchJson '{"op":"Replace","path":"active","value":"False"}'
            $patchResp = Invoke-SmokeRequest -Method 'PATCH' -Url $userUrl -Headers $jsonHeaders -Body $patchBody -HasBody
            $patched = ConvertFrom-JsonSafe $patchResp.Body
            $patchEtag = Get-HeaderValue $patchResp.Headers 'etag'
            Assert-Check ($patchResp.Status -eq 200) ("[" + $tenantId + "] Entra PATCH active string False returns 200 (got " + $patchResp.Status + ")")
            Assert-Check ((Get-JsonValue $patched 'active' $null) -eq $false) ("[" + $tenantId + "] Entra PATCH active string False sets active=false")
            Assert-Check (-not [string]::IsNullOrEmpty($patchEtag) -and $patchEtag -ne $state.ETag) ("[" + $tenantId + "] Entra PATCH changes ETag")
            if (-not [string]::IsNullOrEmpty($patchEtag)) { $state.ETag = $patchEtag }
        } elseif ($tenant.Dialect -eq 'Okta') {
            $patchBody = New-PatchJson '{"op":"replace","path":"active","value":false}'
            $patchResp = Invoke-SmokeRequest -Method 'PATCH' -Url $userUrl -Headers $jsonHeaders -Body $patchBody -HasBody
            $patched = ConvertFrom-JsonSafe $patchResp.Body
            $patchEtag = Get-HeaderValue $patchResp.Headers 'etag'
            Assert-Check ($patchResp.Status -eq 200) ("[" + $tenantId + "] Okta PATCH replace active false returns 200 (got " + $patchResp.Status + ")")
            Assert-Check ((Get-JsonValue $patched 'active' $null) -eq $false) ("[" + $tenantId + "] Okta PATCH replace active false sets active=false")
            Assert-Check (-not [string]::IsNullOrEmpty($patchEtag) -and $patchEtag -ne $state.ETag) ("[" + $tenantId + "] Okta PATCH changes ETag")
            if (-not [string]::IsNullOrEmpty($patchEtag)) { $state.ETag = $patchEtag }
        } else {
            $patchBody = New-PatchJson '{"op":"replace","path":"displayName","value":"Google Smoke Renamed"}'
            $patchResp = Invoke-SmokeRequest -Method 'PATCH' -Url $userUrl -Headers $jsonHeaders -Body $patchBody -HasBody
            $patched = ConvertFrom-JsonSafe $patchResp.Body
            $patchEtag = Get-HeaderValue $patchResp.Headers 'etag'
            Assert-Check ($patchResp.Status -eq 200) ("[" + $tenantId + "] Google PATCH replace displayName returns 200 (got " + $patchResp.Status + ")")
            Assert-Check ((Get-JsonValue $patched 'displayName' '') -eq 'Google Smoke Renamed') ("[" + $tenantId + "] Google PATCH updates displayName")
            Assert-Check (-not [string]::IsNullOrEmpty($patchEtag) -and $patchEtag -ne $state.ETag) ("[" + $tenantId + "] Google PATCH changes ETag")
            if (-not [string]::IsNullOrEmpty($patchEtag)) { $state.ETag = $patchEtag }
        }

        # Stale If-Match on PATCH.
        $staleHeaders = @{ Authorization = 'Bearer ' + $tenant.Token; 'Content-Type' = 'application/scim+json'; 'If-Match' = 'W/"stale"' }
        $stalePatch = New-PatchJson '{"op":"replace","path":"title","value":"Stale"}'
        $staleResp = Invoke-SmokeRequest -Method 'PATCH' -Url $userUrl -Headers $staleHeaders -Body $stalePatch -HasBody
        $staleParsed = ConvertFrom-JsonSafe $staleResp.Body
        Assert-Check ($staleResp.Status -eq 412) ("[" + $tenantId + "] stale If-Match PATCH returns 412 (got " + $staleResp.Status + ")")
        Assert-Check ((Get-JsonValue $staleParsed 'scimType' '') -eq 'invalidVers') ("[" + $tenantId + "] stale If-Match PATCH has scimType invalidVers")

        # Restore active=true.
        if ($tenant.Dialect -eq 'Entra') {
            $restoreBody = New-PatchJson '{"op":"Replace","path":"active","value":"True"}'
        } else {
            $restoreBody = New-PatchJson '{"op":"replace","path":"active","value":true}'
        }
        $restoreResp = Invoke-SmokeRequest -Method 'PATCH' -Url $userUrl -Headers $jsonHeaders -Body $restoreBody -HasBody
        $restored = ConvertFrom-JsonSafe $restoreResp.Body
        $restoreEtag = Get-HeaderValue $restoreResp.Headers 'etag'
        Assert-Check ($restoreResp.Status -eq 200) ("[" + $tenantId + "] restore active=true PATCH returns 200 (got " + $restoreResp.Status + ")")
        Assert-Check ((Get-JsonValue $restored 'active' $null) -eq $true) ("[" + $tenantId + "] restore active=true sets active=true")
        Assert-Check (-not [string]::IsNullOrEmpty($restoreEtag)) ("[" + $tenantId + "] restore active=true returns ETag")
        if ($tenant.Dialect -ne 'Google') {
            Assert-Check ($restoreEtag -ne $state.ETag) ("[" + $tenantId + "] restore active=true changes ETag")
        }
        if (-not [string]::IsNullOrEmpty($restoreEtag)) { $state.ETag = $restoreEtag }

        # Set title, then no-op PATCH must keep the same ETag.
        $titleBody = New-PatchJson '{"op":"replace","path":"title","value":"Engineer"}'
        $titleResp = Invoke-SmokeRequest -Method 'PATCH' -Url $userUrl -Headers $jsonHeaders -Body $titleBody -HasBody
        $titled = ConvertFrom-JsonSafe $titleResp.Body
        $titleEtag = Get-HeaderValue $titleResp.Headers 'etag'
        Assert-Check ($titleResp.Status -eq 200) ("[" + $tenantId + "] PATCH title Engineer returns 200 (got " + $titleResp.Status + ")")
        Assert-Check ((Get-JsonValue $titled 'title' '') -eq 'Engineer') ("[" + $tenantId + "] PATCH title sets Engineer")
        Assert-Check (-not [string]::IsNullOrEmpty($titleEtag) -and $titleEtag -ne $state.ETag) ("[" + $tenantId + "] PATCH title changes ETag")
        if (-not [string]::IsNullOrEmpty($titleEtag)) { $state.ETag = $titleEtag }

        $noopResp = Invoke-SmokeRequest -Method 'PATCH' -Url $userUrl -Headers $jsonHeaders -Body $titleBody -HasBody
        $noopEtag = Get-HeaderValue $noopResp.Headers 'etag'
        $noopParsed = ConvertFrom-JsonSafe $noopResp.Body
        Assert-Check ($noopResp.Status -eq 200) ("[" + $tenantId + "] no-op PATCH returns 200 (got " + $noopResp.Status + ")")
        Assert-Check ((Get-JsonValue $noopParsed 'title' '') -eq 'Engineer') ("[" + $tenantId + "] no-op PATCH keeps title Engineer")
        Assert-Check (-not [string]::IsNullOrEmpty($noopEtag) -and $noopEtag -eq $state.ETag) ("[" + $tenantId + "] no-op PATCH returns the same ETag")

        # PUT full replacement.
        $putBody = '{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"' + $sharedUserName + '","externalId":"' + $externalId + '","displayName":"Smoke PUT ' + $tenantId + '","active":true,"name":{"givenName":"Smoke","familyName":"Updated"},"emails":[{"value":"' + $sharedUserName + '","type":"work","primary":true}]}'
        $putResp = Invoke-SmokeRequest -Method 'PUT' -Url $userUrl -Headers $jsonHeaders -Body $putBody -HasBody
        $putParsed = ConvertFrom-JsonSafe $putResp.Body
        $putEtag = Get-HeaderValue $putResp.Headers 'etag'
        Assert-Check ($putResp.Status -eq 200) ("[" + $tenantId + "] PUT /Users/{id} returns 200 (got " + $putResp.Status + ")")
        Assert-Check ((Get-JsonValue $putParsed 'displayName' '') -eq ('Smoke PUT ' + $tenantId)) ("[" + $tenantId + "] PUT updates displayName")
        Assert-Check ((Get-JsonValue $putParsed 'active' $null) -eq $true) ("[" + $tenantId + "] PUT preserves active=true")
        Assert-Check (-not [string]::IsNullOrEmpty($putEtag) -and $putEtag -ne $state.ETag) ("[" + $tenantId + "] PUT changes ETag")
        if (-not [string]::IsNullOrEmpty($putEtag)) { $state.ETag = $putEtag }

        # Group with member, then user groups projection.
        $groupDisplay = 'Smoke Group ' + $tenantId + ' ' + $suffix
        $groupBody = '{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"' + $groupDisplay + '","members":[{"value":"' + $state.Id + '","type":"User"}]}'
        $groupCreate = Invoke-SmokeRequest -Method 'POST' -Url ($scimBase + '/Groups') -Headers $jsonHeaders -Body $groupBody -HasBody
        $groupParsed = ConvertFrom-JsonSafe $groupCreate.Body
        $groupId = [string](Get-JsonValue $groupParsed 'id' '')
        $groupEtag = Get-HeaderValue $groupCreate.Headers 'etag'
        $groupMembersRaw = Get-JsonValue $groupParsed 'members' $null
        $groupMembers = @()
        if ($null -ne $groupMembersRaw) { $groupMembers = @($groupMembersRaw) }
        Assert-Check ($groupCreate.Status -eq 201) ("[" + $tenantId + "] POST /Groups returns 201 (got " + $groupCreate.Status + ")")
        Assert-Check (-not [string]::IsNullOrEmpty($groupId)) ("[" + $tenantId + "] POST /Groups returns group id")
        Assert-Check ($groupMembers.Count -eq 1 -and ([string](Get-JsonValue $groupMembers[0] 'value' '')) -eq $state.Id) ("[" + $tenantId + "] POST /Groups returns member")
        Assert-Check (-not [string]::IsNullOrEmpty($groupEtag)) ("[" + $tenantId + "] POST /Groups returns ETag")
        $state.GroupId = $groupId
        $state.GroupETag = $groupEtag

        $userGet = Invoke-SmokeRequest -Method 'GET' -Url $userUrl -Headers $auth
        $userGetParsed = ConvertFrom-JsonSafe $userGet.Body
        $userGroupsRaw = Get-JsonValue $userGetParsed 'groups' $null
        $userGroups = @()
        if ($null -ne $userGroupsRaw) { $userGroups = @($userGroupsRaw) }
        $foundGroup = $false
        foreach ($groupRef in $userGroups) {
            if ($null -ne $groupRef -and ([string](Get-JsonValue $groupRef 'value' '')) -eq $groupId) {
                $foundGroup = $true
            }
        }
        Assert-Check ($userGet.Status -eq 200) ("[" + $tenantId + "] GET /Users/{id} returns 200 (got " + $userGet.Status + ")")
        Assert-Check $foundGroup ("[" + $tenantId + "] GET /Users/{id} groups includes created group id")

        # Delete user: group membership is removed and the group ETag changes.
        $deleteUser = Invoke-SmokeRequest -Method 'DELETE' -Url $userUrl -Headers $auth
        Assert-Check ($deleteUser.Status -eq 204) ("[" + $tenantId + "] DELETE /Users/{id} returns 204 (got " + $deleteUser.Status + ")")
        $userMissing = Invoke-SmokeRequest -Method 'GET' -Url $userUrl -Headers $auth
        Assert-Check ($userMissing.Status -eq 404) ("[" + $tenantId + "] GET deleted user returns 404 (got " + $userMissing.Status + ")")

        $groupGet = Invoke-SmokeRequest -Method 'GET' -Url ($scimBase + '/Groups/' + $groupId) -Headers $auth
        $groupGetParsed = ConvertFrom-JsonSafe $groupGet.Body
        $groupGetEtag = Get-HeaderValue $groupGet.Headers 'etag'
        $remainingMembersRaw = Get-JsonValue $groupGetParsed 'members' $null
        $remainingMembers = @()
        if ($null -ne $remainingMembersRaw) { $remainingMembers = @($remainingMembersRaw) }
        $remainingNonEmpty = $false
        foreach ($member in $remainingMembers) {
            if ($null -ne $member) { $remainingNonEmpty = $true }
        }
        Assert-Check ($groupGet.Status -eq 200) ("[" + $tenantId + "] GET /Groups/{id} returns 200 (got " + $groupGet.Status + ")")
        Assert-Check (-not $remainingNonEmpty) ("[" + $tenantId + "] group has no members after user delete")
        Assert-Check (-not [string]::IsNullOrEmpty($groupGetEtag) -and $groupGetEtag -ne $groupEtag) ("[" + $tenantId + "] group ETag changed after user delete")

        $deleteGroup = Invoke-SmokeRequest -Method 'DELETE' -Url ($scimBase + '/Groups/' + $groupId) -Headers $auth
        Assert-Check ($deleteGroup.Status -eq 204) ("[" + $tenantId + "] DELETE /Groups/{id} returns 204 (got " + $deleteGroup.Status + ")")
    }

    Write-Host '--- Forwarded headers ---'
    $forwardedHeaders = @{
        Authorization = 'Bearer ' + $tokenEntra
        'Content-Type' = 'application/scim+json'
        'X-Forwarded-Proto' = 'https'
        'X-Forwarded-Host' = 'public.example.test'
        'X-Forwarded-For' = '203.0.113.10'
    }
    $publicPrefix = 'https://public.example.test/scim/v2/'
    $fwUserName = 'smoke-fw-' + $suffix + '@example.com'
    $fwUserBody = '{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"' + $fwUserName + '","displayName":"Forwarded User","active":true}'
    $fwCreate = Invoke-SmokeRequest -Method 'POST' -Url ($scimBase + '/Users') -Headers $forwardedHeaders -Body $fwUserBody -HasBody
    $fwCreated = ConvertFrom-JsonSafe $fwCreate.Body
    $fwUserId = [string](Get-JsonValue $fwCreated 'id' '')
    $fwLocation = Get-HeaderValue $fwCreate.Headers 'location'
    $fwMeta = Get-JsonValue $fwCreated 'meta' $null
    $fwMetaLocation = [string](Get-JsonValue $fwMeta 'location' '')
    Assert-Check ($fwCreate.Status -eq 201) ("Forwarded POST /Users returns 201 (got " + $fwCreate.Status + ")")
    Assert-Check ($fwLocation.StartsWith($publicPrefix)) ("Forwarded POST /Users Location uses public https URL (got '" + $fwLocation + "')")
    Assert-Check ($fwMetaLocation.StartsWith($publicPrefix)) ("Forwarded POST /Users meta.location uses public https URL (got '" + $fwMetaLocation + "')")

    $fwGroupBody = '{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Forwarded Group ' + $suffix + '","members":[{"value":"' + $fwUserId + '","type":"User"}]}'
    $fwGroupCreate = Invoke-SmokeRequest -Method 'POST' -Url ($scimBase + '/Groups') -Headers $forwardedHeaders -Body $fwGroupBody -HasBody
    $fwGroupParsed = ConvertFrom-JsonSafe $fwGroupCreate.Body
    $fwGroupId = [string](Get-JsonValue $fwGroupParsed 'id' '')
    $fwGroupMembersRaw = Get-JsonValue $fwGroupParsed 'members' $null
    $fwGroupMembers = @()
    if ($null -ne $fwGroupMembersRaw) { $fwGroupMembers = @($fwGroupMembersRaw) }
    $fwMemberRef = ''
    if ($fwGroupMembers.Count -gt 0) {
        $fwMemberRef = [string](Get-JsonValue $fwGroupMembers[0] '$ref' '')
    }
    Assert-Check ($fwGroupCreate.Status -eq 201) ("Forwarded POST /Groups returns 201 (got " + $fwGroupCreate.Status + ")")
    Assert-Check ($fwMemberRef.StartsWith($publicPrefix)) ("Forwarded group member `$ref uses public https URL (got '" + $fwMemberRef + "')")

    if (-not [string]::IsNullOrEmpty($fwGroupId)) {
        $fwDeleteGroup = Invoke-SmokeRequest -Method 'DELETE' -Url ($scimBase + '/Groups/' + $fwGroupId) -Headers $entraAuth
        Assert-Check ($fwDeleteGroup.Status -eq 204) ("Forwarded test group cleanup returns 204 (got " + $fwDeleteGroup.Status + ")")
    }
    if (-not [string]::IsNullOrEmpty($fwUserId)) {
        $fwDeleteUser = Invoke-SmokeRequest -Method 'DELETE' -Url ($scimBase + '/Users/' + $fwUserId) -Headers $entraAuth
        Assert-Check ($fwDeleteUser.Status -eq 204) ("Forwarded test user cleanup returns 204 (got " + $fwDeleteUser.Status + ")")
    }

    Assert-Check (-not $firstProc.HasExited) 'First app process is still running before demo-token guard check'

    Write-Host '--- Demo-token guard ---'
    foreach ($name in @('Scim__DatabasePath', 'Scim__Tenants__0__Tokens__0', 'Scim__Tenants__1__Tokens__0', 'Scim__Tenants__2__Tokens__0')) {
        Remove-Item -Path ('Env:' + $name) -ErrorAction SilentlyContinue
    }
    $env:Scim__TrustForwardedHeaders = 'true'

    $guardPort = Get-FreeTcpPort
    $guardOut = Join-Path $tmpDir 'guard-stdout.log'
    $guardErr = Join-Path $tmpDir 'guard-stderr.log'
    $guardArgs = '"' + $dllPath + '" --urls http://127.0.0.1:' + $guardPort
    $guardProc = Start-Process -FilePath $dotnet -ArgumentList $guardArgs -WorkingDirectory $projectDir -RedirectStandardOutput $guardOut -RedirectStandardError $guardErr -PassThru -NoNewWindow
    $guardHandle = $guardProc.Handle
    $guardExited = $guardProc.WaitForExit(15000)
    Assert-Check $guardExited 'Demo-token guard process exits within 15 seconds'
    if ($guardExited) {
        $guardExitCode = $guardProc.ExitCode
        $guardErrText = ''
        if (Test-Path -LiteralPath $guardErr) {
            $guardErrText = [System.IO.File]::ReadAllText($guardErr)
        }
        $guardNonZero = ($null -ne $guardExitCode -and ([int]$guardExitCode) -ne 0)
        Assert-Check $guardNonZero ("Demo-token guard exits non-zero (exit code " + $guardExitCode + ")")
        Assert-Check ($guardErrText -match 'demo') 'Demo-token guard stderr mentions demo'
        $demoTokens = @('demo-entra-token-change-me-0001', 'demo-okta-token-change-me-0002', 'demo-google-token-change-me-0003')
        $leakedDemoToken = $false
        foreach ($demoToken in $demoTokens) {
            if ($guardErrText.Contains($demoToken)) {
                $leakedDemoToken = $true
            }
        }
        Assert-Check (-not $leakedDemoToken) 'Demo-token guard stderr does not contain any literal demo token'
    } else {
        Add-Failure 'Demo-token guard exits non-zero'
        Add-Failure 'Demo-token guard stderr mentions demo'
        Add-Failure 'Demo-token guard stderr does not contain any literal demo token'
    }

    Assert-Check (-not $firstProc.HasExited) 'First app process is still running after demo-token guard check'
    $healthAfterGuard = Invoke-SmokeRequest -Method 'GET' -Url ($baseUrl + '/healthz')
    Assert-Check ($healthAfterGuard.Status -eq 200) 'First app still healthy after demo-token guard check'

    if ($null -ne $guardProc) {
        Stop-AppProcess $guardProc
        $guardProc = $null
    }

    Write-Host '--- Demo-token guard bypass attempts ---'
    Clear-SmokeEnvironment
    $env:Scim__TrustForwardedHeaders = 'false'
    $env:Scim__DatabasePath = Join-Path $tmpDir 'demo-guard.db'
    $bypassPorts = @(Get-DistinctFreePorts -Count 3)
    $kestrelBindPort = [int]$bypassPorts[0]
    $httpPortsPort = [int]$bypassPorts[1]
    $nonLoopbackPort = [int]$bypassPorts[2]

    # (a) Kestrel endpoint environment variable binding on all interfaces.
    $env:Kestrel__Endpoints__Http__Url = 'http://0.0.0.0:' + $kestrelBindPort
    $kestrelOut = Join-Path $tmpDir 'guard-kestrel-stdout.log'
    $kestrelErr = Join-Path $tmpDir 'guard-kestrel-stderr.log'
    $kestrelArgs = '"' + $dllPath + '"'
    $rejectProc = Start-Process -FilePath $dotnet -ArgumentList $kestrelArgs -WorkingDirectory $projectDir -RedirectStandardOutput $kestrelOut -RedirectStandardError $kestrelErr -PassThru -NoNewWindow
    $kestrelHandle = $rejectProc.Handle
    Assert-GuardRejected -Label 'Kestrel endpoint guard' -Process $rejectProc -StderrPath $kestrelErr -ProbePort $kestrelBindPort
    $rejectProc = $null
    Remove-Item -Path 'Env:Kestrel__Endpoints__Http__Url' -ErrorAction SilentlyContinue

    # (b) HTTP_PORTS with no explicit Urls configured.
    $noUrlRoot = Join-Path $tmpDir 'no-url-config'
    New-Item -ItemType Directory -Path $noUrlRoot -Force | Out-Null
    $shippedSettingsText = [System.IO.File]::ReadAllText((Join-Path $projectDir 'appsettings.json'), [System.Text.Encoding]::UTF8)
    $noUrlSettings = $shippedSettingsText | ConvertFrom-Json
    $noUrlSettings.PSObject.Properties.Remove('Urls')
    Write-Utf8NoBom -Path (Join-Path $noUrlRoot 'appsettings.json') -Content ($noUrlSettings | ConvertTo-Json -Depth 10)
    $env:HTTP_PORTS = [string]$httpPortsPort
    $httpPortsOut = Join-Path $tmpDir 'guard-http-ports-stdout.log'
    $httpPortsErr = Join-Path $tmpDir 'guard-http-ports-stderr.log'
    $rejectProc = Start-Process -FilePath $dotnet -ArgumentList ('"' + $dllPath + '"') -WorkingDirectory $noUrlRoot -RedirectStandardOutput $httpPortsOut -RedirectStandardError $httpPortsErr -PassThru -NoNewWindow
    $httpPortsHandle = $rejectProc.Handle
    Assert-GuardRejected -Label 'HTTP_PORTS guard' -Process $rejectProc -StderrPath $httpPortsErr -ProbePort $httpPortsPort
    $rejectProc = $null
    Remove-Item -Path 'Env:HTTP_PORTS' -ErrorAction SilentlyContinue

    # (c) Non-loopback Urls environment override.
    $env:Urls = 'http://0.0.0.0:' + $nonLoopbackPort
    $nonLoopbackOut = Join-Path $tmpDir 'guard-nonloopback-stdout.log'
    $nonLoopbackErr = Join-Path $tmpDir 'guard-nonloopback-stderr.log'
    $rejectProc = Start-Process -FilePath $dotnet -ArgumentList ('"' + $dllPath + '"') -WorkingDirectory $projectDir -RedirectStandardOutput $nonLoopbackOut -RedirectStandardError $nonLoopbackErr -PassThru -NoNewWindow
    $nonLoopbackHandle = $rejectProc.Handle
    Assert-GuardRejected -Label 'Non-loopback Urls guard' -Process $rejectProc -StderrPath $nonLoopbackErr -ProbePort $nonLoopbackPort
    $rejectProc = $null
    Remove-Item -Path 'Env:Urls' -ErrorAction SilentlyContinue

    Write-Host '--- Demo tokens on loopback and untrusted forwarded headers ---'
    Clear-SmokeEnvironment
    $env:Scim__TrustForwardedHeaders = 'false'
    $env:Scim__DatabasePath = Join-Path $tmpDir 'demo-app.db'
    $demoPorts = @(Get-DistinctFreePorts -Count 1)
    $demoPort = [int]$demoPorts[0]
    $demoBaseUrl = 'http://127.0.0.1:' + $demoPort
    $demoScimBase = $demoBaseUrl + '/scim/v2'
    $demoOut = Join-Path $tmpDir 'demo-app-stdout.log'
    $demoErr = Join-Path $tmpDir 'demo-app-stderr.log'
    $demoArgs = '"' + $dllPath + '" --urls ' + $demoBaseUrl
    $demoProc = Start-Process -FilePath $dotnet -ArgumentList $demoArgs -WorkingDirectory $projectDir -RedirectStandardOutput $demoOut -RedirectStandardError $demoErr -PassThru -NoNewWindow
    $demoHandle = $demoProc.Handle
    $demoHealthy = Wait-ForHealth -Process $demoProc -BaseUrl $demoBaseUrl -TimeoutSeconds 30
    Assert-Check $demoHealthy 'Demo-token app starts on loopback with TrustForwardedHeaders=false'
    if ($demoHealthy) {
        $demoOutText = Read-SharedText -Path $demoOut
        $demoErrText = Read-SharedText -Path $demoErr
        $demoLogText = $demoOutText + "`n" + $demoErrText
        Assert-Check ($demoLogText -match 'Demo bearer tokens are in use') 'Demo-token app logs a demo-token warning'
        Assert-Check ($demoLogText.Contains('entra-local') -and $demoLogText.Contains('okta-local') -and $demoLogText.Contains('google-local')) 'Demo-token warning lists tenant IDs'
        $demoLogLeaks = $false
        foreach ($demoToken in $script:demoTokens) {
            if ($demoLogText.Contains($demoToken)) {
                $demoLogLeaks = $true
            }
        }
        Assert-Check (-not $demoLogLeaks) 'Demo-token logs do not contain any literal demo token'

        $demoAuth = @{ Authorization = 'Bearer ' + $script:demoTokens[0] }
        $demoList = Invoke-SmokeRequest -Method 'GET' -Url ($demoScimBase + '/Users') -Headers $demoAuth
        Assert-Check ($demoList.Status -eq 200) ("Demo-token GET /Users returns 200 (got " + $demoList.Status + ")")

        $demoFwHeaders = @{
            Authorization = 'Bearer ' + $script:demoTokens[0]
            'Content-Type' = 'application/scim+json'
            'X-Forwarded-Proto' = 'https'
            'X-Forwarded-Host' = 'public.example.test'
            'X-Forwarded-For' = '203.0.113.10'
        }
        $demoUserName = 'smoke-demo-fw-' + $suffix + '@example.com'
        $demoUserBody = '{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"' + $demoUserName + '","displayName":"Demo Forwarded Ignored","active":true}'
        $demoCreate = Invoke-SmokeRequest -Method 'POST' -Url ($demoScimBase + '/Users') -Headers $demoFwHeaders -Body $demoUserBody -HasBody
        $demoCreated = ConvertFrom-JsonSafe $demoCreate.Body
        $demoLocation = Get-HeaderValue $demoCreate.Headers 'location'
        $demoMeta = Get-JsonValue $demoCreated 'meta' $null
        $demoMetaLocation = [string](Get-JsonValue $demoMeta 'location' '')
        $demoPrefix = $demoScimBase + '/Users/'
        Assert-Check ($demoCreate.Status -eq 201) ("Demo-token forwarded POST /Users returns 201 (got " + $demoCreate.Status + ")")
        Assert-Check ($demoLocation.StartsWith($demoPrefix) -and -not $demoLocation.Contains('public.example.test')) ("Demo-token app ignores X-Forwarded headers for Location (got '" + $demoLocation + "')")
        Assert-Check ($demoMetaLocation.StartsWith($demoPrefix) -and -not $demoMetaLocation.Contains('public.example.test')) ("Demo-token app ignores X-Forwarded headers for meta.location (got '" + $demoMetaLocation + "')")
    } else {
        if (Test-Path -LiteralPath $demoOut) {
            Get-Content -LiteralPath $demoOut -Tail 40
        }
        if (Test-Path -LiteralPath $demoErr) {
            Get-Content -LiteralPath $demoErr -Tail 40
        }
        Add-Failure 'Demo-token loopback startup checks skipped because the app did not become healthy.'
    }
    Stop-AppProcess $demoProc
    $demoProc = $null

    Write-Host '--- Whitespace-padded short token rejection ---'
    Clear-SmokeEnvironment
    $env:Scim__TrustForwardedHeaders = 'false'
    $env:Scim__DatabasePath = Join-Path $tmpDir 'padded-token.db'
    $env:Scim__Tenants__0__Tokens__0 = '               a'
    $env:Scim__Tenants__1__Tokens__0 = $tokenOkta
    $env:Scim__Tenants__2__Tokens__0 = $tokenGoogle
    $paddedPorts = @(Get-DistinctFreePorts -Count 1)
    $paddedPort = [int]$paddedPorts[0]
    $paddedOut = Join-Path $tmpDir 'padded-token-stdout.log'
    $paddedErr = Join-Path $tmpDir 'padded-token-stderr.log'
    $paddedArgs = '"' + $dllPath + '" --urls http://127.0.0.1:' + $paddedPort
    $rejectProc = Start-Process -FilePath $dotnet -ArgumentList $paddedArgs -WorkingDirectory $projectDir -RedirectStandardOutput $paddedOut -RedirectStandardError $paddedErr -PassThru -NoNewWindow
    $paddedHandle = $rejectProc.Handle
    $paddedExited = $rejectProc.WaitForExit(15000)
    Assert-Check $paddedExited 'Padded short token process exits within 15 seconds'
    if ($paddedExited) {
        $paddedExitCode = $rejectProc.ExitCode
        $paddedNonZero = ($null -ne $paddedExitCode -and ([int]$paddedExitCode) -ne 0)
        Assert-Check $paddedNonZero ("Padded short token exits non-zero (exit code " + $paddedExitCode + ")")
        $paddedErrText = ''
        if (Test-Path -LiteralPath $paddedErr) {
            $paddedErrText = [System.IO.File]::ReadAllText($paddedErr)
        }
        Assert-Check ($paddedErrText -match 'shorter than 16') 'Padded short token stderr reports minimum token length'
    } else {
        Stop-AppProcess $rejectProc
        Add-Failure 'Padded short token exits non-zero'
        Add-Failure 'Padded short token stderr reports minimum token length'
    }
    if ($paddedExited) {
        Stop-AppProcess $rejectProc
    }
    $rejectProc = $null

    Write-Host '--- Configuration precedence (environment over Local, command line over environment) ---'
    Clear-SmokeEnvironment
    $precedenceRoot = Join-Path $tmpDir 'precedence-root'
    New-Item -ItemType Directory -Path $precedenceRoot -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $projectDir 'appsettings.json') -Destination (Join-Path $precedenceRoot 'appsettings.json')
    $precedencePorts = @(Get-DistinctFreePorts -Count 3)
    $localPort = [int]$precedencePorts[0]
    $envUrlPort = [int]$precedencePorts[1]
    $cliPort = [int]$precedencePorts[2]
    $localTokenEntra = New-RandomToken
    $localTokenOkta = New-RandomToken
    $localTokenGoogle = New-RandomToken
    $envTokenEntra = New-RandomToken
    $localSettings = @"
{
  "Urls": "http://127.0.0.1:$localPort",
  "Scim": {
    "BasePath": "/scim/v2",
    "DatabasePath": "data/ignored-local.db",
    "TrustForwardedHeaders": false,
    "Tenants": [
      { "Id": "entra-local", "Provider": "EntraId", "Tokens": [ "$localTokenEntra" ] },
      { "Id": "okta-local", "Provider": "Okta", "Tokens": [ "$localTokenOkta" ] },
      { "Id": "google-local", "Provider": "GoogleWorkspace", "Tokens": [ "$localTokenGoogle" ] }
    ]
  }
}
"@
    Write-Utf8NoBom -Path (Join-Path $precedenceRoot 'appsettings.Local.json') -Content $localSettings
    $env:Scim__DatabasePath = Join-Path $tmpDir 'precedence.db'
    $env:Scim__Tenants__0__Tokens__0 = $envTokenEntra
    $env:ASPNETCORE_URLS = 'http://127.0.0.1:' + $envUrlPort
    $precedenceBaseUrl = 'http://127.0.0.1:' + $cliPort
    $precedenceOut = Join-Path $tmpDir 'precedence-stdout.log'
    $precedenceErr = Join-Path $tmpDir 'precedence-stderr.log'
    $precedenceArgs = '"' + $dllPath + '" --urls ' + $precedenceBaseUrl
    $demoProc = Start-Process -FilePath $dotnet -ArgumentList $precedenceArgs -WorkingDirectory $precedenceRoot -RedirectStandardOutput $precedenceOut -RedirectStandardError $precedenceErr -PassThru -NoNewWindow
    $precedenceHandle = $demoProc.Handle
    $precedenceHealthy = Wait-ForHealth -Process $demoProc -BaseUrl $precedenceBaseUrl -TimeoutSeconds 30
    Assert-Check $precedenceHealthy 'Precedence app listens on command-line --urls instead of Local/environment Urls'
    if ($precedenceHealthy) {
        $envPrecedenceAuth = @{ Authorization = 'Bearer ' + $envTokenEntra }
        $envPrecedenceList = Invoke-SmokeRequest -Method 'GET' -Url ($precedenceBaseUrl + '/scim/v2/Users') -Headers $envPrecedenceAuth
        Assert-Check ($envPrecedenceList.Status -eq 200) ("Environment token overrides appsettings.Local.json token (got " + $envPrecedenceList.Status + ")")
        $localPrecedenceAuth = @{ Authorization = 'Bearer ' + $localTokenEntra }
        $localPrecedenceList = Invoke-SmokeRequest -Method 'GET' -Url ($precedenceBaseUrl + '/scim/v2/Users') -Headers $localPrecedenceAuth
        Assert-Check ($localPrecedenceList.Status -eq 401) ("Local token is ignored when an environment override exists (got " + $localPrecedenceList.Status + ")")
        $demoPrecedenceAuth = @{ Authorization = 'Bearer ' + $script:demoTokens[0] }
        $demoPrecedenceList = Invoke-SmokeRequest -Method 'GET' -Url ($precedenceBaseUrl + '/scim/v2/Users') -Headers $demoPrecedenceAuth
        Assert-Check ($demoPrecedenceList.Status -eq 401) ("appsettings.Local.json token overrides shipped demo token (got " + $demoPrecedenceList.Status + ")")
    } else {
        if (Test-Path -LiteralPath $precedenceOut) {
            Get-Content -LiteralPath $precedenceOut -Tail 40
        }
        if (Test-Path -LiteralPath $precedenceErr) {
            Get-Content -LiteralPath $precedenceErr -Tail 40
        }
        Add-Failure 'Precedence checks skipped because the app did not become healthy.'
    }
    Stop-AppProcess $demoProc
    $demoProc = $null
} catch {
    $fatalError = $true
    Add-Failure ('Unexpected error: ' + $_.Exception.Message)
} finally {
    Stop-AppProcess $rejectProc
    Stop-AppProcess $demoProc
    Stop-AppProcess $guardProc
    Stop-AppProcess $firstProc
    foreach ($name in $envNames) {
        $savedValue = $savedEnv[$name]
        if ($null -eq $savedValue) {
            Remove-Item -Path ('Env:' + $name) -ErrorAction SilentlyContinue
        } else {
            Set-Item -Path ('Env:' + $name) -Value $savedValue
        }
    }
    Start-Sleep -Milliseconds 300
    for ($attempt = 0; $attempt -lt 5; $attempt++) {
        if (-not (Test-Path -LiteralPath $tmpDir)) {
            break
        }
        Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
        if (Test-Path -LiteralPath $tmpDir) {
            Start-Sleep -Milliseconds 300
        }
    }
}

if ($script:failures.Count -eq 0 -and -not $fatalError) {
    Write-Host ("SMOKE PASS: " + $script:passCount + " checks passed.")
    exit 0
} else {
    Write-Host ("SMOKE FAIL: " + $script:passCount + " passed, " + $script:failures.Count + " failed.")
    foreach ($failure in $script:failures) {
        Write-Host ('  - ' + $failure)
    }
    exit 1
}
