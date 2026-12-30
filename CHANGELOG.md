# Changelog

All notable changes to ScimKit are documented here. The format follows Keep a Changelog and the project uses Semantic Versioning.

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
