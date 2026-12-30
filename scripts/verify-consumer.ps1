[CmdletBinding()]
param(
    [string]$Dotnet = '',
    [string]$PackageDirectory = '',
    [string]$Version = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($Dotnet)) {
    $localDotnet = Join-Path $repoRoot '.dotnet/dotnet.exe'
    $Dotnet = if (Test-Path -LiteralPath $localDotnet) { $localDotnet } else { 'dotnet' }
}
else {
    $cmd = Get-Command $Dotnet -ErrorAction SilentlyContinue
    if ($null -ne $cmd) { $Dotnet = $cmd.Source }
}
if (-not (Test-Path -LiteralPath $Dotnet)) {
    $cmd = Get-Command $Dotnet -ErrorAction SilentlyContinue
    if ($null -ne $cmd) { $Dotnet = $cmd.Source }
}
if (-not (Test-Path -LiteralPath $Dotnet)) { throw "dotnet host not found: $Dotnet" }
if ([string]::IsNullOrWhiteSpace($PackageDirectory)) {
    $PackageDirectory = Join-Path $repoRoot 'artifacts/packages'
}
$PackageDirectory = [System.IO.Path]::GetFullPath($PackageDirectory)
if (-not (Test-Path -LiteralPath $PackageDirectory)) { throw "package directory not found: $PackageDirectory" }
if ([string]::IsNullOrWhiteSpace($Version)) {
    $props = Get-Content -LiteralPath (Join-Path $repoRoot 'Directory.Build.props') -Raw
    $prefix = ([regex]::Match($props, '<VersionPrefix>([^<]+)</VersionPrefix>')).Groups[1].Value
    $suffix = ([regex]::Match($props, '<VersionSuffix>([^<]+)</VersionSuffix>')).Groups[1].Value
    if ([string]::IsNullOrWhiteSpace($prefix)) { throw 'VersionPrefix not found.' }
    $Version = if ($suffix) { "$prefix-$suffix" } else { $prefix }
}

$tmpRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('scimkit-consumer-' + [Guid]::NewGuid().ToString('N'))
$packageCache = Join-Path $tmpRoot 'nuget-cache'
New-Item -ItemType Directory -Force -Path $tmpRoot, $packageCache | Out-Null
$token = 'consumer-token-0123456789'

$program = @'
using Microsoft.EntityFrameworkCore;
using ScimKit;
using ScimKit.AspNetCore;
using ScimKit.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var dbPath = Path.Combine(AppContext.BaseDirectory, "pilot.db");
builder.Services.AddDbContext<ScimDbContext>(options => options.UseSqlite($"Data Source={dbPath}"));
builder.Services.AddScimKit(options => options.AddTenant("pilot", "consumer-token-0123456789"));
builder.Services.AddScimKitEntityFrameworkCore<ScimDbContext>();
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ScimDbContext>();
    db.Database.EnsureCreated();
}
app.MapGet("/healthz", () => "ok");
app.MapScimKit();
app.Run();
'@

try {
    foreach ($framework in @('net10.0', 'net11.0')) {
        $projectDir = Join-Path $tmpRoot ("pilot-" + $framework.Replace('.', '-'))
        New-Item -ItemType Directory -Force -Path $projectDir | Out-Null
        $sqliteVersion = if ($framework -eq 'net10.0') { '10.0.16' } else { '11.0.1' }
        $csproj = @"
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>$framework</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <AssemblyName>ScimKit.Consumer.Pilot</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="ScimKit.AspNetCore" Version="$Version" />
    <PackageReference Include="ScimKit.EntityFrameworkCore" Version="$Version" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="$sqliteVersion" />
  </ItemGroup>
</Project>
"@
        $projectFile = Join-Path $projectDir 'Pilot.csproj'
        [System.IO.File]::WriteAllText($projectFile, $csproj, (New-Object System.Text.UTF8Encoding($false)))
        [System.IO.File]::WriteAllText((Join-Path $projectDir 'Program.cs'), $program, (New-Object System.Text.UTF8Encoding($false)))

        $escapedPackageDir = [System.Security.SecurityElement]::Escape($PackageDirectory)
        $nugetConfig = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$escapedPackageDir" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
"@
        $nugetConfigPath = Join-Path $projectDir 'NuGet.config'
        [System.IO.File]::WriteAllText($nugetConfigPath, $nugetConfig, (New-Object System.Text.UTF8Encoding($false)))
        $restoreArgs = @('restore', $projectFile, '--configfile', $nugetConfigPath, '--packages', $packageCache, '--nologo', '-v', 'q')
        & $Dotnet @restoreArgs
        if ($LASTEXITCODE -ne 0) { throw "Consumer restore failed for $framework." }
        $buildArgs = @('build', $projectFile, '-c', 'Release', '--no-restore', '--nologo', '-v', 'q')
        & $Dotnet @buildArgs
        if ($LASTEXITCODE -ne 0) { throw "Consumer build failed for $framework." }

        $dll = Join-Path $projectDir "bin/Release/$framework/ScimKit.Consumer.Pilot.dll"
        if (-not (Test-Path -LiteralPath $dll)) { throw "Consumer output missing: $dll" }
        $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
        $listener.Start()
        $port = ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port
        $listener.Stop()
        $stdout = Join-Path $projectDir 'stdout.log'
        $stderr = Join-Path $projectDir 'stderr.log'
        $process = Start-Process -FilePath $Dotnet -ArgumentList @($dll, '--urls', "http://127.0.0.1:$port") -WorkingDirectory $projectDir -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        try {
            $baseUrl = "http://127.0.0.1:$port"
            $ready = $false
            for ($i = 0; $i -lt 60; $i++) {
                try {
                    $health = Invoke-WebRequest -Uri "$baseUrl/healthz" -UseBasicParsing -TimeoutSec 2
                    if ($health.StatusCode -eq 200) { $ready = $true; break }
                }
                catch { Start-Sleep -Milliseconds 250 }
            }
            if (-not $ready) {
                $err = if (Test-Path $stderr) { Get-Content $stderr -Raw } else { '' }
                throw "Consumer host $framework did not become ready. $err"
            }
            $headers = @{ Authorization = "Bearer $token" }
            $list = Invoke-RestMethod -Uri "$baseUrl/scim/v2/Users" -Headers $headers -Method Get -TimeoutSec 5
            if ($list.totalResults -ne 0) { throw "Expected empty user list in $framework pilot." }
            $body = '{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"pilot@example.com","displayName":"Pilot User"}'
            $created = Invoke-WebRequest -Uri "$baseUrl/scim/v2/Users" -Headers $headers -Method Post -ContentType 'application/scim+json' -Body $body -UseBasicParsing -TimeoutSec 5
            if ($created.StatusCode -ne 201) { throw "Expected 201 from consumer host ($framework), got $($created.StatusCode)." }
            Write-Host "OK consumer pilot $framework (ScimKit $Version) created a user via EF Core SQLite."
        }
        finally {
            if ($process -and -not $process.HasExited) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue }
        }
    }
}
finally {
    if (Test-Path -LiteralPath $tmpRoot) {
        try { Remove-Item -LiteralPath $tmpRoot -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    }
}
