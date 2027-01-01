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

## Post-release verification (NuGet, site, Paddle and GitHub Release)

- NuGet Trusted Publishing workflow `Publish NuGet packages (Trusted Publishing)` run `53124039664` (environment `nuget-release` approved) completed successfully from tag `v1.1.0` / commit `66e079cddb3c0cd0d65c44f413d202623cc3df68`.
- All four `.nupkg` and all four `.snupkg` packages were pushed: `ScimKit`, `ScimKit.AspNetCore`, `ScimKit.EntityFrameworkCore`, `ScimKit.Testing` version `1.1.0`.
- Flat-container v3 and NuGet package pages now list `1.1.0`; package pages show the new README (Small Business License and Commercial License terms) for all four packages.
- Downloaded packages from nuget.org contain `licenses/LICENSE-SMALL-BUSINESS.md` and `licenses/LICENSE-COMMERCIAL.md` (version `2027-01-01`), do not contain `licenses/LICENSE-COMMUNITY.md`, and pass `dotnet nuget verify --all` with the `NuGet.org Repository by Microsoft` repository signature.
- Remote-only fresh consumer pilot (NuGet.config pointing only to nuget.org, isolated package cache): host projects on `net10.0` and `net11.0` restored `ScimKit.AspNetCore 1.1.0` + `ScimKit.EntityFrameworkCore 1.1.0` from nuget.org, built with 0 warnings/errors, created a user via EF Core SQLite and returned `201 Created`.
- CI workflow `workflow_dispatch` on branch `release/1.1.0` run `53123729038` and CI on `main` passed; documentation Pages run `53125203210` deployed the updated site. Live site shows Small Business / Commercial Standard / Enterprise pricing, Small Business License section, Terms version `2027-01-01` and `config.js` version `2027-01-01` with matching hashes.
- Live Paddle checkout verification from the updated production site (`https://scimkit.codeblinders.dev/checkout.html`): the checkout request was accepted by `checkout-service.paddle.com/transaction-checkout` (HTTP 201) and its `custom_data` contained `terms_version=2027-01-01`, `license_version=2027-01-01`, `terms_hash=5fc8ee3cacf8b1c421cd98f532353f8202ddb7b98c24853c932a2ca323fef334`, `license_hash=5760b25f566a1e4de41d5319442f385d03862c8458e7776d36566a265e2bdacf`, `accepted_at`, checkout reference and confirmations. This created a Paddle draft transaction `txn_01mb8cmf7tdmb8th7m1ww834pv` (no payment taken).
- Live and sandbox workers were deployed with `TERMS_VERSION=2027-01-01` and `LICENSE_VERSION=2027-01-01`; both `/health` endpoints return `{"ok":true,"service":"scimkit-license-api"}` and worker unit tests pass (8/8).
- GitHub Release <https://github.com/ald3nte/ScimKit/releases/tag/v1.1.0> published with 9 assets (4 `.nupkg`, 4 `.snupkg`, `SHA256SUMS.txt`) and immutable-release protection enabled.

## Residual follow-ups

- A full zero-value live Paddle transaction with the new acceptance metadata was not repeated because the Paddle merchant dashboard sessions expired and the worker's live Paddle API key lacks price/discount management permissions (`403` on `/prices` and `/discounts`). The code path is unchanged from the 1.0.0 live E2E test (webhook -> D1 -> Resend certified on 2026-12-30); only the version metadata changed and was verified in the live checkout request and worker unit tests. Re-run the zero-value E2E after merchant login if full new-version D1 evidence is required.
- `1.0.0` was deprecated on NuGet for all four packages (`ScimKit`, `ScimKit.AspNetCore`, `ScimKit.EntityFrameworkCore`, `ScimKit.Testing`) with reason `Other` and message: "Superseded by 1.1.0. ScimKit now offers a free Small Business License below USD 1,000,000 annual gross revenue; 1.0.0 remains under its original license terms. See https://scimkit.codeblinders.dev/pricing.html". NuGet notes that deprecation propagation may take several hours.
