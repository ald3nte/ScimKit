# Changelog

All notable changes to ScimKit are documented here. The format follows Keep a Changelog and the project uses Semantic Versioning.

## [1.1.0] - 2027-01-01

### Changed
- Replaced the non-commercial Community License with the free **Small Business License**: free for individuals and for organizations with Annual Gross Revenue below USD 1,000,000 (consolidated with affiliates), including commercial production use; a 30-day evaluation remains available for any organization.
- The Commercial License is required for organizations with Annual Gross Revenue at or above USD 1,000,000 and remains available voluntarily to smaller organizations. Commercial Standard stays at $199/year per legal entity; Commercial Enterprise starts from $899/year.
- Updated website pricing, FAQ, Terms of Service, checkout acceptance metadata and license files to version 2027-01-01. Packages include `LICENSE-SMALL-BUSINESS.md` (replacing `LICENSE-COMMUNITY.md`).
- No public API or behavioral changes; all four packages are versioned 1.1.0. Version 1.0.0 remains available under its original license terms and is superseded by 1.1.0.
## [1.0.0] - 2026-12-30

### Added
- Dual-license model: Community License for individuals and non-commercial use, Commercial License for business and production use. Added `LICENSE.md`, `LICENSE-COMMUNITY.md`, `LICENSE-COMMERCIAL.md`, `CLA.md`, `CONTRIBUTING.md`, `SECURITY.md`, `SUPPORT.md`, `CODE_OF_CONDUCT.md` and `THIRD-PARTY-NOTICES.md`.
- Commercial licensing infrastructure: pricing and legal pages at `https://scimkit.codeblinders.dev/`, Paddle checkout configuration and a Cloudflare Worker (`infra/paddle-worker`) that fulfills Paddle purchases, issues `SCK-YYYY-NNNN` certificates and records acceptance metadata in D1.
- `ScimKitOptions.LicenseId` informational setting for recording a Commercial License certificate ID (not enforced at runtime in v1).
- `samples/ScimKit.MinimalApp`: SQLite-backed multi-provider host with Entra ID, Okta and Google Workspace tenant profiles, startup guard for demo tokens, configuration precedence tests and `scripts/smoke-minimal-app.ps1` (188 checks).
- `ScimKit.Testing` Google Workspace lifecycle scenario and provider dialect overload for `AddTenant` (`EntraId`, `Okta`, `GoogleWorkspace`, `Auto`).
- Integration runbooks for Entra ID, Okta and Google Workspace, including live-verification findings and known provider limitations.
- Documentation website (`site/`) with GitHub Pages deployment, quick start, protocol reference, security/operations, testing and provider integration guides.
- Package metadata: `RepositoryUrl`, `PackageProjectUrl`, copyright, release notes link, license acceptance flag and license/notice files in all four packages.

### Changed
- Hardened the MinimalApp startup validation, configuration precedence, loopback demo-token guard and SQLite busy-timeout handling.
- Updated public documentation and repository layout; internal release planning, cost and audit notes are kept outside the public repository.
- Updated `.NET` support messaging: targets `net10.0` and `net11.0`; .NET 8 and .NET 9 are unsupported.

### Fixed
- Okta SCIM 2.0 Header Auth API token documentation now requires the literal `Bearer ` prefix.
- EF Core transactional and retry behavior covered for group membership updates and atomic deletes; added regression coverage for concurrency, normalized Unicode filters and package metadata.
- EF Core `sortBy` ordering now applies provider binary collations so ordinal ordering of normalized attributes matches across SQLite, SQL Server and PostgreSQL.

### Security and release engineering
- `ScimKitOptions.Tokens` is no longer publicly exposed, bearer tokens are trimmed consistently on configuration, and `MapScimKit` no longer mutates the shared options instance.
- Added PublicApiAnalyzers with shipped/unshipped API baselines, SourceLink, deterministic symbol packages (`.snupkg`), package validation and NuGet audit policy.
- CI matrix expanded to Windows/Linux, `net10.0`/`net11.0`, SQL Server 2022 and PostgreSQL 17 provider tests, package content/consumer verification, dependency review, CodeQL and Dependabot.
- Added `scripts/verify-packages.ps1` and `scripts/verify-consumer.ps1`; verification builds a fresh consumer host against the local package feed on both target frameworks.
- Added DocFX API reference generation (`docs/docfx.json`) published at `https://scimkit.codeblinders.dev/docs/api/` and validated in CI.
- Verified Paddle Live checkout, webhook handling, license issuance, Resend email delivery and D1 registration end to end with a zero-value live test transaction; the temporary test price and discount were archived and the worker restored to the standard annual price.

### Known limitations
- No `/Bulk`, no custom schema persistence, EF Core supports only documented indexed filter/sort attributes, no bundled migrations, no rate limiting.
- EF Core is tested against SQLite, SQL Server 2022 and PostgreSQL 17 on `net10.0` and `net11.0` (schema and operations; ScimKit does not ship provider migrations). Other relational providers are not covered by the CI matrix.
- Entra ID group provisioning (requires Entra ID P1 or higher) and Okta Push Groups were not exercised live; see `docs/operations/live-provider-evidence.md`.
- XML documentation is generated for all packages and the API reference is published, but some advanced public members do not yet have individual XML doc comments; `CS1591` remains suppressed and documentation coverage will improve in 1.x updates.

## [1.0.0-preview.1] - 2026-12-28

### Added
- `ScimKit` (Core): SCIM 2.0 User/Group/enterprise extension models, reflection-free JSON serialization, RFC 7644 span-based filter parser (no regexes; length/depth/node/token limits), attribute bags and filter evaluator, PATCH path parser and PATCH engine with Entra ID / Okta compatibility, attribute projection (`attributes` / `excludedAttributes`), ETag helpers, store contracts, PII masker.
- `ScimKit.AspNetCore`: `AddScimKit` / `MapScimKit`, multi-tenant `ScimBearer` authentication with hashed fixed-time token validation and rotation, `ScimBearerPolicy` (does not override application defaults), Users/Groups CRUD + PATCH, discovery endpoints (`ServiceProviderConfig`, `ResourceTypes`, `Schemas`), `/Bulk` → `501`, body/JSON/filter/PATCH limits, RFC 7644 error mapping, privacy-safe `ActivitySource`/`Meter` telemetry, hosting request-log filter for query-string PII.
- `ScimKit.EntityFrameworkCore`: `ScimDbContext` / `ApplyScimKitModel`, tenant-isolated stores and filter translator for indexed attributes, optimistic concurrency, set-based group membership updates with `ExecuteDeleteAsync` inside a transaction, SQLite-tested.
- `ScimKit.Testing`: `InMemoryScimStore`, `ScimTestServer`, `ScimTestClient`, `ScimScenarioRunner` (Entra ID user/group, Okta user/group, tenant isolation), `ScimWebApplicationFactory<TEntryPoint>`.
- Documentation: README, Architecture Decision Records, integration runbooks for Entra ID / Okta / Google Workspace, build and operations checklist, CI and NuGet Trusted Publishing workflows.
- Benchmarks (BenchmarkDotNet) and AOT/trim sample.

### Known limitations
- No `/Bulk`, no custom schema persistence, EF Core supports only documented indexed filter/sort attributes, no bundled migrations, no rate limiting.
