# ScimKit 1.0.0 release evidence

Date: 2026-12-30. Version: `1.0.0` (stable). Target frameworks: `net10.0` and `net11.0`.

## Local verification gate

- `dotnet build ScimKit.sln -c Release`: 0 warnings, 0 errors.
- Unit/contract/HTTP/EF Core tests on `net10.0`: **391 passed, 0 failed, 0 skipped** with SQL Server 2022 and PostgreSQL 17 test containers available.
- Unit/contract/HTTP/EF Core tests on `net11.0`: **391 passed, 0 failed, 0 skipped** with SQL Server 2022 and PostgreSQL 17 test containers available.
  - SQL Server and PostgreSQL are exercised by `SqlServerStoreContractTests`, `PostgreSqlStoreContractTests` and `SqlProviderHttpScenarioTests` via `SCIMKIT_TEST_SQLSERVER` / `SCIMKIT_TEST_POSTGRES`.
  - SQL ordering uses provider binary collations (`BINARY` on SQLite, `Latin1_General_100_BIN2` on SQL Server, `C` on PostgreSQL).
- MinimalApp end-to-end smoke (`scripts/smoke-minimal-app.ps1 -Framework net11.0`): **188 checks passed**, covering Entra ID, Okta and Google Workspace tenant profiles against SQLite.
- Package verification (`scripts/verify-packages.ps1`): **4 `.nupkg` + 4 `.snupkg`** verified (license, README, icon, XML docs, symbols, metadata, dependency groups, no unintended files).
- Fresh consumer pilot (`scripts/verify-consumer.ps1`): isolated NuGet cache, local package feed + nuget.org; host projects on `net10.0` and `net11.0` built, started, returned an empty SCIM list and created a user via EF Core SQLite (`201 Created`).
- API reference: DocFX 2.82.0 generated **112 API HTML pages** from the four packages; published at <https://scimkit.codeblinders.dev/docs/api/>.

## CI matrix

GitHub Actions `.github/workflows/ci.yml` runs on `main` and pull requests:

- `build-test` matrix: `ubuntu-latest` and `windows-latest` x `net10.0` and `net11.0`.
- `sql-providers`: SQL Server 2022 and PostgreSQL 17 service containers with both target frameworks.
- `smoke-minimal-app (windows-latest)`: MinimalApp smoke with `dotnet` from PATH on `net11.0`.
- `pack-verify`: packs only the four library projects, verifies packages, builds fresh consumer hosts on both TFMs and uploads packages + SHA-256 checksums.
- `aot-sample (linux-x64)`: Native AOT publish and HTTP smoke of `ScimKit.SampleAot`.
- `docs-api`: DocFX build validation and artifact upload.
- `dependency-audit`: NuGet vulnerability audit with `NuGetAuditMode=all`.

Additional workflows: `codeql.yml` (C# and Actions), `dependency-review.yml` (pull requests), `pages.yml` (documentation site + API reference), `publish.yml` (tag validation, full build/test/pack/verify + NuGet Trusted Publishing with environment `nuget-release`).

Repository hardening enabled: secret scanning + push protection, Dependabot alerts and security updates, private vulnerability reporting, branch ruleset for `main` with required checks, tag ruleset for `v*`, and immutable releases.

## Live Paddle payments E2E (production)

- Live worker: `https://scimkit-api.codeblinders.dev` (custom domain, D1 `scimkit-licenses`).
- Live checkout domain `scimkit.codeblinders.dev` was submitted and **approved** by Paddle (Checkout approved).
- Standard live product: `ScimKit Commercial Standard` (`pro_01mb3kg1pkbtp08xc0bfmd5za0`), annual price `pri_01mb3kgs3wbn2q7b96nv6pxt6c` ($199/year). The live checkout overlay loads the standard price and reaches the payment step.
- Zero-value live E2E test: a temporary one-time live price (`pri_01mb3xxj71wm2ht9k88gh22wr4`) and a 100% single-use discount code restricted to the ScimKit product were created in the live Paddle account, used for a real Paddle Live checkout from `https://scimkit.codeblinders.dev/checkout.html`, then archived.
  - Paddle transaction: `txn_01mb3xy2ax5ae28tn4jfxkrm2v` (`completed`).
  - Webhook event: `evt_01mb3xzhr3rnmnbkbsrz5vp87r` (`transaction.completed`) -> `webhook_events.status = completed`.
  - License issued: `SCK-2026-0001` (active) recorded in live D1, certificate HTML/text generated.
  - Email sent via Resend: message ID `01a2c7df-ce0c-79df-b421-30b9fc957f24`, `email_sent_at` recorded in D1.
- Cleanup: temporary price archived, discount archived, worker redeployed with the standard price `pri_01mb3kgs3wbn2q7b96nv6pxt6c`, and the test license record marked `revoked` with reason `live-e2e-test-cleanup`.

## Provider compatibility

Live provider lifecycle evidence for Microsoft Entra ID (Free), Okta (Integrator Free) and Google Workspace (custom SCIM beta) is recorded in [`live-provider-evidence.md`](live-provider-evidence.md). Unverified live items are explicitly marked: Entra ID group provisioning requires P1+, and Okta Push Groups was not exercised live.

## Post-release verification (NuGet and GitHub Release)

- NuGet Trusted Publishing workflow `Publish NuGet packages (Trusted Publishing)` run `52797847191` (environment `nuget-release` approved) completed successfully from tag `v1.0.0` / commit `9c4f0d3d90f6ffb7c6e049fff50c6c4b5a841cef`.
- All four `.nupkg` and all four `.snupkg` packages were pushed: `ScimKit`, `ScimKit.AspNetCore`, `ScimKit.EntityFrameworkCore`, `ScimKit.Testing` version `1.0.0`.
- Flat-container v3 and NuGet search now list `1.0.0` for all four IDs. Package pages show the bundled README, icon, dual-license files, repository link and `net10.0`/`net11.0` TFMs.
- `dotnet nuget verify --all` on packages downloaded from nuget.org confirms `Repository` signature by `CN=NuGet.org Repository by Microsoft` for all four packages.
- Remote-only fresh consumer pilot (NuGet.config pointing only to nuget.org, isolated package cache): host projects on `net10.0` and `net11.0` restored `ScimKit.AspNetCore 1.0.0` + `ScimKit.EntityFrameworkCore 1.0.0` from nuget.org, built with 0 warnings/errors, created a user via EF Core SQLite and returned `201 Created`.
- GitHub Release <https://github.com/ald3nte/ScimKit/releases/tag/v1.0.0> published with 9 assets (4 `.nupkg`, 4 `.snupkg`, `SHA256SUMS.txt`) and immutable-release protection enabled.
- Documentation site and API reference are live at <https://scimkit.codeblinders.dev/> and <https://scimkit.codeblinders.dev/docs/api/>.

## Known limitations and deferred items

- No `/Bulk`, no custom schema persistence, EF Core supports only documented indexed filter/sort attributes, no bundled migrations, no rate limiting.
- XML documentation files are generated and DocFX API reference is published, but some advanced public members do not yet have individual XML comments (`CS1591` remains suppressed).
- Entra ID group provisioning (P1+) and Okta Push Groups remain unverified live.
- SBOM/attestation and author signing are deferred for 1.0: packages use NuGet Trusted Publishing, checksums and nuget.org repository signing.
- EF Core tests cover SQLite, SQL Server 2022 and PostgreSQL 17; other relational providers are not in the CI matrix.
