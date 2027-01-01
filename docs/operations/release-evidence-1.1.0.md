# ScimKit 1.1.0 release evidence

Date: 2027-01-01. Version: `1.1.0` (stable). Target frameworks: `net10.0` and `net11.0`.

## Release focus

- License model change: the free **Small Business License** replaces the non-commercial Community License. It is free for individuals and for organizations (with Affiliates) whose Annual Gross Revenue is below USD 1,000,000, including commercial production use, plus a 30-day evaluation for any organization.
- The **Commercial License** is required at or above USD 1,000,000 Annual Gross Revenue and remains optional for smaller organizations. Commercial Standard remains $199/year per legal entity; Commercial Enterprise remains from $899/year.
- No public API or behavioral changes; all four packages are versioned `1.1.0`. Version `1.0.0` remains available under its original license terms.

## Local verification gate

- `dotnet build ScimKit.sln -c Release`: 0 warnings, 0 errors.
- Tests on `net10.0`: **391 passed, 0 failed, 0 skipped** with SQL Server 2022 and PostgreSQL 17 test containers.
- Tests on `net11.0`: **391 passed, 0 failed, 0 skipped** with SQL Server 2022 and PostgreSQL 17 test containers.
- MinimalApp smoke (`scripts/smoke-minimal-app.ps1 -Framework net11.0`): **188 checks passed**.
- Package verification (`scripts/verify-packages.ps1`): **4 `.nupkg` + 4 `.snupkg`** verified, including `licenses/LICENSE-SMALL-BUSINESS.md`, `licenses/LICENSE-COMMERCIAL.md`, README, icon, XML docs and symbols.
- Fresh consumer pilot (`scripts/verify-consumer.ps1 -Version 1.1.0`): host projects on `net10.0` and `net11.0` built with 0 warnings/errors and created a user via EF Core SQLite (`201 Created`).
- Legal metadata verification (`scripts/verify-legal-metadata.ps1`): terms/license version `2027-01-01`, hashes in `site/assets/config.js` match `site/terms.html` and `LICENSE-COMMERCIAL.md`, checkout/worker/package references consistent.
- Worker unit tests (`node --test infra/paddle-worker/test/worker.test.mjs`): 8 passed.
- API reference: DocFX 2.82.0 generated 112 API HTML pages.
- Worker deployed to live (`scimkit-api.codeblinders.dev`) and sandbox (`scimkit-api-sandbox.codeblinders.dev`) with `TERMS_VERSION=2027-01-01` and `LICENSE_VERSION=2027-01-01`; both health endpoints return `{"ok":true,"service":"scimkit-license-api"}`.

## Post-release verification

To be completed after NuGet publication, documentation-site deployment, live zero-value Paddle E2E test and GitHub Release publication.
