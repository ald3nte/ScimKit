# Build, release and operations checklist

## Local verification

- [ ] Run the full local gate:

  ```powershell
  .\.dotnet\dotnet.exe build ScimKit.sln -c Release
  .\.dotnet\dotnet.exe test tests\ScimKit.Tests\ScimKit.Tests.csproj -c Release -f net10.0
  .\.dotnet\dotnet.exe test tests\ScimKit.Tests\ScimKit.Tests.csproj -c Release -f net11.0
  # Pack only the four library projects:
  dotnet pack src\ScimKit\ScimKit.csproj -c Release --no-build -o artifacts\packages
  dotnet pack src\ScimKit.AspNetCore\ScimKit.AspNetCore.csproj -c Release --no-build -o artifacts\packages
  dotnet pack src\ScimKit.EntityFrameworkCore\ScimKit.EntityFrameworkCore.csproj -c Release --no-build -o artifacts\packages
  dotnet pack src\ScimKit.Testing\ScimKit.Testing.csproj -c Release --no-build -o artifacts\packages
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts\verify-packages.ps1 -PackageDirectory artifacts\packages
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts\verify-legal-metadata.ps1
  ```

- [ ] Run SQL provider tests in CI (`sql-providers` job) or locally with `SCIMKIT_TEST_SQLSERVER` and `SCIMKIT_TEST_POSTGRES` pointing to SQL Server 2022 and PostgreSQL 17 test databases.

- [ ] AOT/trim publish sample: `dotnet publish samples\ScimKit.SampleAot -c Release -f net11.0 -r win-x64 --self-contained -o artifacts\aot` and smoke `/healthz`, `/scim/v2/ServiceProviderConfig`, `POST /Users`, filtered list, PATCH.
- [ ] Run the minimal-app smoke test (all three tenant profiles): `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\smoke-minimal-app.ps1`.
- [ ] Benchmark smoke (must target `net10.0` host; BenchmarkDotNet 0.15.8 does not recognize the `net11.0` runtime moniker):

  ```powershell
  $env:PATH = (Resolve-Path .dotnet).Path + ';' + $env:PATH
  .\.dotnet\dotnet.exe run --project benchmarks\ScimKit.Benchmarks -c Release -f net10.0 -- --filter "*FilterParserBenchmarks*" --job short
  ```

- [ ] Inspect `.nupkg` contents: README, `LICENSE.md`, `licenses/LICENSE-SMALL-BUSINESS.md`, `licenses/LICENSE-COMMERCIAL.md`, third-party notices, `icon.png`, XML docs, only intended assemblies, symbols in `.snupkg`, and correct dependency versions (`EF Core 10.0.16` on `net10.0`, `11.0.1` on `net11.0`).

### Package signing decision

Packages published to nuget.org are repository-signed automatically by nuget.org. Author signing with a certificate is optional and is not required for the 1.0 release; no signing keys are stored in the repository or CI. If author signing is added later, it will use a separately managed certificate outside this repository.

## Release checklist

- [ ] Confirm the four NuGet IDs (`ScimKit`, `ScimKit.AspNetCore`, `ScimKit.EntityFrameworkCore`, `ScimKit.Testing`) and the package owner before publishing.
- [ ] Build all packages from the final tagged commit with the same version across all four packages.
- [ ] Publish through NuGet Trusted Publishing (OIDC) from a protected GitHub environment; do not store a long-lived API key in the repository.
- [ ] Verify the package page: README rendering, icon, license, dependencies, XML docs and source link.
- [ ] Publish or verify the public documentation and links before announcing the release.

## Operating ScimKit in production

- Run behind HTTPS and a reverse proxy / WAF; forward `X-Forwarded-*` only from trusted proxies if `meta.location` and `$ref` need the public scheme/host (ScimKit builds them from the current request).
- Keep tenant bearer tokens in a secret store; configure two tokens per tenant during rotation and remove old ones afterwards. For dynamic secrets implement `IScimTenantTokenValidator`.
- Add ASP.NET Core rate limiting at the host level on `/scim/v2/*` (ScimKit does not include a limiter).
- Keep default `ScimKitOptions.ReduceHostingRequestLogging = true` (or redact query strings in your own request logging): filters can contain e-mail addresses.
- Configure OpenTelemetry to consume `ActivitySource` and `Meter` named `ScimKit`; do not add processors that export raw request URLs/query strings.
- If using EF Core: generate and review migrations, use a resilient connection, and consider compiled models for startup performance. `ScimDbContext` is not AOT-compatible.
- EF Core filter support is intentionally limited to indexed attributes; clients filtering by other attributes receive `400 invalidFilter`. Document this in your provisioning guide or provide a custom store implementing `IScimUserStore`/`IScimGroupStore`.

## Compatibility notes

- Targets `net10.0` (LTS) and `net11.0` (STS). .NET 8 (end of support November 2026) and .NET 9 (end of support May 2026) are unsupported.
- Local SDK is pinned in `global.json` to `11.0.101`; `install-dotnet.ps1` installs SDK 11.0.101 + 10.0.405 locally. System `dotnet` older than 10/11 cannot resolve `global.json` `paths`.
- `/Bulk` is a future candidate; v1.0 advertises `bulk.supported=false` and returns `501`.
