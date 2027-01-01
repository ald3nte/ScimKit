# ScimKit

**SCIM 2.0 Server & Multi-Tenant Provisioning Toolkit for ASP.NET Core** — add RFC 7643/7644 provisioning for Microsoft Entra ID, Okta and Google Workspace to a .NET SaaS without an external SCIM service or extra infrastructure.

ScimKit runs entirely in-process in your ASP.NET Core application. It ships a span-based SCIM filter parser (no regexes), an RFC 7644 PATCH engine with Entra ID / Okta compatibility, multi-tenant bearer authentication with token rotation, privacy-safe OpenTelemetry metrics/traces, EF Core stores with set-based group membership updates, and a testing harness with ready-made provisioner scenarios.

> **License:** source-available dual license (not OSI open source). **Free** under the Small Business License for individuals and for organizations with Annual Gross Revenue **below USD 1,000,000** (including commercial production); **Commercial License required at or above USD 1,000,000**. See [License](#license) and [`LICENSE.md`](https://github.com/ald3nte/ScimKit/blob/main/LICENSE.md).
>
> Status: **1.1.0** (stable). Targets `net10.0` and `net11.0`; see [Versioning and support policy](https://github.com/ald3nte/ScimKit/blob/main/docs/operations/versioning-and-support.md).

## Project links

- **Documentation:** https://scimkit.codeblinders.dev/
- **NuGet packages:** [`ScimKit`](https://www.nuget.org/packages/ScimKit), [`ScimKit.AspNetCore`](https://www.nuget.org/packages/ScimKit.AspNetCore), [`ScimKit.EntityFrameworkCore`](https://www.nuget.org/packages/ScimKit.EntityFrameworkCore), [`ScimKit.Testing`](https://www.nuget.org/packages/ScimKit.Testing)
- **Repository / issues:** [GitHub](https://github.com/ald3nte/ScimKit) · [Issues](https://github.com/ald3nte/ScimKit/issues)
- **Security:** [SECURITY.md](https://github.com/ald3nte/ScimKit/blob/main/SECURITY.md) (report vulnerabilities privately)
- **Support:** [SUPPORT.md](https://github.com/ald3nte/ScimKit/blob/main/SUPPORT.md)
- **Contributing / CLA:** [CONTRIBUTING.md](https://github.com/ald3nte/ScimKit/blob/main/CONTRIBUTING.md) · [CLA.md](https://github.com/ald3nte/ScimKit/blob/main/CLA.md)
- **Versioning and support policy:** [versioning-and-support.md](https://github.com/ald3nte/ScimKit/blob/main/docs/operations/versioning-and-support.md)
- **Changelog:** [CHANGELOG.md](https://github.com/ald3nte/ScimKit/blob/main/CHANGELOG.md)
- **License and pricing:** [License](https://github.com/ald3nte/ScimKit/blob/main/LICENSE.md) · [Pricing](https://scimkit.codeblinders.dev/pricing.html)

## Packages

| Package | Purpose | TFMs |
|---|---|---|
| `ScimKit` | Core models, JSON (source-generated + manual converters), filter parser/evaluator, PATCH engine, attribute projection, store contracts, ETag helpers, telemetry primitives, PII masker | `net10.0`, `net11.0` |
| `ScimKit.AspNetCore` | Minimal API endpoints (`/Users`, `/Groups`, discovery), multi-tenant bearer auth, limits, RFC 7644 error mapping, OpenTelemetry | `net10.0`, `net11.0` |
| `ScimKit.EntityFrameworkCore` | `ScimDbContext`, entity model, EF filter translator, tenant-isolated stores, `ExecuteDeleteAsync` membership diff | `net10.0`, `net11.0` |
| `ScimKit.Testing` | In-memory store, `ScimTestServer`, typed `ScimTestClient`, Entra/Okta/tenant-isolation scenarios, `ScimWebApplicationFactory<TEntryPoint>` | `net10.0`, `net11.0` |

.NET 8 (end of support November 2026) and .NET 9 (end of support May 2026) are **not** supported. `ScimKit` and `ScimKit.AspNetCore` are built with `IsAotCompatible=true`; EF Core does not claim AOT compatibility.

## Quick start (in-memory)

```csharp
using ScimKit;
using ScimKit.AspNetCore;
using ScimKit.Testing;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddScimKit(options =>
{
    // One tenant, multiple tokens = zero-downtime rotation. Tokens are hashed (SHA-256) and
    // compared in fixed time; they are never logged.
    options.AddTenant("acme", "current-bearer-token-0123456789", "previous-bearer-token-0123456789");
    options.AddTenant("globex", "globex-bearer-token-0123456789");
});

// For production replace this with AddScimKitEntityFrameworkCore<ScimDbContext>().
builder.Services.AddScimKitInMemoryStores();

var app = builder.Build();
app.MapScimKit(); // default base path: /scim/v2
app.Run();
```

Configure your identity provider (Entra ID "Provisioning", Okta SCIM 2.0 app, Google Workspace) with:

- **Tenant URL / SCIM connector base URL:** `https://your-app.example.com/scim/v2`
- **Secret token:** one of the configured tenant bearer tokens (sent as `Authorization: Bearer <token>`).

Every request is mapped to the tenant that owns the token. A resource that exists in another tenant is indistinguishable from a missing one (`404`). The same `userName` / `displayName` may exist in different tenants; uniqueness is enforced per tenant.

### Endpoints

| Method | Path | Notes |
|---|---|---|
| `GET/POST` | `/Users` | list (`filter`, `startIndex`, `count`, `sortBy`, `sortOrder`, `attributes`, `excludedAttributes`) / create (`201`, `Location`, `ETag`) |
| `GET/PUT/PATCH/DELETE` | `/Users/{id}` | `ETag`, `If-Match`, `If-None-Match`; `password` is never stored or returned |
| `GET/POST` | `/Groups` | same list/create semantics |
| `GET/PUT/PATCH/DELETE` | `/Groups/{id}` | membership is validated against the same tenant and hydrated (`display`, `type`, `$ref`) |
| `GET` | `/ServiceProviderConfig`, `/ResourceTypes`, `/ResourceTypes/{id}`, `/Schemas`, `/Schemas/{id}` | RFC 7644 discovery (authentication required) |
| any | `/Bulk` | `501` — bulk is intentionally out of scope for v1.0 (`bulk.supported=false`) |

Responses use `Content-Type: application/scim+json; charset=utf-8`. Errors use the RFC 7644 `Error` envelope (`schemas`, `scimType`, `detail`, `status`) and never echo request values.

## PATCH and ETag behavior

- `op` and attribute names are case-insensitive; `active` accepts `true`/`false` and `"True"`/`"False"` (Entra ID sends strings); `members` accepts objects, arrays, string IDs and a single object for a list (Entra ID and Okta forms).
- `remove` without `path` returns `400 noTarget`; removing a required or read-only attribute returns `400 mutability`.
- `replace`/`add` on complex attributes (`name`, enterprise extension, `manager`) merge sub-attributes; unspecified sub-attributes are left unchanged (RFC 7644 §3.5.2.3).
- `replace` with a `valuePath` filter and no match returns `400 noTarget`; `remove` with a `valuePath` filter and no match is an idempotent success (important for Entra ID retries).
- A PATCH that does not change resource content does **not** bump `meta.version` or `meta.lastModified`.
- `meta.version` is a weak ETag (`W/"..."`) and is also sent as the `ETag` header. `If-Match` accepts a single tag, a comma-separated list or `*`; a mismatch returns `412 invalidVers`. Without `If-Match`, the service still performs an optimistic concurrency check between read and write.
- `If-None-Match` on `GET` returns `304` with the current `ETag`.

### Filter support

The parser implements RFC 7644 §3.4.2.2 on `ReadOnlySpan<char>` without regular expressions, with hard limits (default: 4096 chars, depth 16, 128 AST nodes, 512 tokens). String comparisons are case-insensitive. `ne` is true only when the attribute exists and no value equals the literal; absent attributes compare false; `not` negates the whole expression.

| Store | Filtered attributes |
|---|---|
| In-memory (`ScimKit.Testing`) | All core User/Group attributes, enterprise extension, multi-valued `valuePath` filters, `meta.*` |
| EF Core (`ScimKit.EntityFrameworkCore`) | `User`: `id`, `externalId`, `userName`, `displayName`, `active`, `meta.created`, `meta.lastModified`. `Group`: `id`, `externalId`, `displayName`, `meta.created`, `meta.lastModified`. Other paths return `400 invalidFilter` with a clear message. |

EF Core supports `eq/ne/co/sw/ew/gt/ge/lt/le/pr` where meaningful for the attribute type (`id` supports `eq/ne/pr`; `active` supports `eq/ne/pr`). Sorting is supported for the same attribute set (default: `meta.created`, then `id`).

`attributes` / `excludedAttributes` are supported on list responses and on every single-resource response (GET by id, POST, PUT, PATCH); the `ETag`/`Location` headers always describe the full resource. `schemas` and `id` are always returned, `password` is never returned, `meta` is returned by default or when explicitly requested via `attributes`.

## EF Core setup

```csharp
using Microsoft.EntityFrameworkCore;
using ScimKit.AspNetCore;
using ScimKit.EntityFrameworkCore;

builder.Services.AddDbContext<ScimDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Scim")));
    // SQLite, SQL Server and PostgreSQL are covered by the CI test matrix.
    // Other EF Core relational providers can be used with the documented model.

builder.Services.AddScimKit(options =>
{
    options.AddTenant("acme", "current-bearer-token-0123456789");
});
builder.Services.AddScimKitEntityFrameworkCore<ScimDbContext>();
```

Create the schema with EF Core migrations in your application (ScimKit ships the model, not provider-specific migrations):

```powershell
dotnet ef migrations add InitialScim --context ScimDbContext
dotnet ef database update --context ScimDbContext
```

You can also derive from `ScimDbContext` to add your own entities; the base `OnModelCreating` calls `ApplyScimKitModel()`. `ScimKit.EntityFrameworkCore` requires EF Core `10.0.16` on `net10.0` and `11.0.1` on `net11.0`, and references `Microsoft.EntityFrameworkCore.Relational` for `ExecuteDeleteAsync`/`ToTable`.

Schema and behavior notes:

- Tables: `ScimUsers`, `ScimGroups`, `ScimGroupMembers`. Keys are composite `(TenantId, Id)`; unique indexes on `(TenantId, UserNameNormalized)` and `(TenantId, DisplayNameNormalized)`.
- Every store query includes an explicit `TenantId` predicate (no ambient global query filters).
- Case-insensitive string filters/sorts use pre-normalized columns computed in .NET with `ToLowerInvariant()` (`UserNameNormalized`, `DisplayNameNormalized`, `ExternalIdNormalized`). This keeps Unicode (non-ASCII) filtering correct on SQLite, SQL Server and PostgreSQL instead of relying on SQL `LOWER()`/`LIKE` ASCII semantics. Ordinal `sortBy` ordering uses provider binary collations (`BINARY` on SQLite, `Latin1_General_100_BIN2` on SQL Server, `C` on PostgreSQL).
- Group membership replacement loads only lightweight member projections (`MemberId`, `MemberType`, `Display`) with `AsNoTracking()` and never attaches the collection to the change tracker. Removals use `ExecuteDeleteAsync`; retained members whose `display`/`type` changed (e.g. after a user rename) are persisted with `ExecuteUpdateAsync`; new members are inserted. Replacing members with an empty list issues one set-based delete without loading IDs.
- Membership changes and transactional resource deletes run inside `Database.CreateExecutionStrategy()`, so consumers using retry-on-failure execution strategies (for example SQL Server `EnableRetryOnFailure()`) are supported. Each retry starts with `ChangeTracker.Clear()` so entities are reloaded and post-save state is not reused. ScimKit stores expect a scoped per-request `DbContext`; if you reuse one context for unrelated tracked writes around a store call, those tracked entities will be detached by the clear.
- Schema note: if you created a database from an earlier pre-1.0 ScimKit preview build, add a migration for the normalized columns (`DisplayNameNormalized`, `ExternalIdNormalized` on `ScimUsers`; `ExternalIdNormalized` on `ScimGroups`) and backfill them with `ToLowerInvariant()` values before relying on case-insensitive filters/sorts.
- Deleting a user or group also cleans up group memberships/parent references in the **same transaction** through `IScimAtomicStore` (implemented by the EF Core and in-memory stores). A failed cleanup rolls the delete back.
- `DataJson` stores the canonical SCIM resource (excluding members, `meta` and `password`); indexed columns are authoritative and overlaid on reads.
- EF Core does not claim Native AOT compatibility.

## Security and privacy by default

- **Bearer validation:** tokens are configured per tenant, hashed with SHA-256 and compared with `CryptographicOperations.FixedTimeEquals` over every configured entry (no early exit, no length leak). For dynamic secrets implement `IScimTenantTokenValidator` and register it after `AddScimKit`.
- **Isolation:** tenant identity comes only from the authenticated principal; cross-tenant IDs and group members are rejected or invisible. `ScimBearer` is registered as an additional authentication scheme and **does not** change your application's default schemes or policies.
- **Limits:** request body 1 MiB by default (checked from `Content-Length` and while streaming; chunked bodies included), JSON depth 64, filter length/depth/node/token limits, PATCH path 512 characters (`400 invalidValue`), PATCH operations 100, page size 200, indexed string attributes (`userName`, `displayName`, `externalId`) 256 characters (`400 invalidValue`), tenant IDs 128 characters.
- **Telemetry:** `ActivitySource` and `Meter` are named `ScimKit`. Tags/metric tags contain only operation, resource type, HTTP status, `scim.tenant.hash` (12 hex chars of SHA-256 of the tenant ID) and optional filter/PATCH counts. Never logged or tagged: tokens, `Authorization`, filter text, query strings, request bodies, IDs, user names, e-mails, display names or `If-Match` values.
- **Hosting request logs:** ASP.NET Core's `Microsoft.AspNetCore.Hosting.Diagnostics` logs raw URLs (including SCIM query strings with filter values) at Information level. By default `AddScimKit` adds a `Warning` filter for that category (`ScimKitOptions.ReduceHostingRequestLogging = true`). Set it to `false` and redact URLs yourself if you need those logs.
- **PII masker:** `ScimPiiMasker.MaskEmail`, `MaskUserName`, `MaskName`, `MaskValue` are available for your own logs.
- `password` is accepted for compatibility, never stored, never returned and never logged.
- Rate limiting, WAF, TLS and database encryption are host responsibilities; ScimKit is designed to sit behind them.

### Commercial License ID in code

Commercial license holders can record their certificate number on `ScimKitOptions`. This is informational only in v1; it is not validated or enforced at runtime:

```csharp
builder.Services.AddScimKit(options =>
{
    options.LicenseId = "SCK-2026-0001"; // from your license certificate
    options.AddTenant("acme", "current-bearer-token-0123456789");
});
```

## Testing your integration

```csharp
using ScimKit.Testing;

await using var server = await ScimTestServer.CreateAsync();
var client = server.CreateClient(); // test-tenant / test-token-0123456789

var result = await ScimScenarioRunner.RunEntraIdUserLifecycleAsync(client);
Assert.True(result.Passed, result.ToString());
```

Available scenarios: `RunEntraIdUserLifecycleAsync`, `RunEntraIdGroupMembershipAsync`, `RunOktaUserLifecycleAsync`, `RunOktaGroupLifecycleAsync`, `RunGoogleWorkspaceUserLifecycleAsync`, `RunTenantIsolationAsync`. A second tenant is available via `server.CreateClient(ScimTestServer.OtherTenantId)`.

`ScimTestClient` never throws on 4xx/5xx; it returns `ScimResponse<T>` with `StatusCode`, `Resource`, `Error`, `ETag`, `Location`, `RawBody`, `ContentType`. Use `SendRawAsync` for invalid payloads/content types.

For applications that already call `AddScimKit` and `MapScimKit`, `ScimWebApplicationFactory<TEntryPoint>` registers the in-memory store and default test tenants and exposes `CreateScimClient()`.

## Minimal app sample

`samples/ScimKit.MinimalApp` is a minimal SQLite-backed multi-provider host (`net10.0`/`net11.0`) with Entra ID, Okta and Google Workspace tenants side by side. `scripts/smoke-minimal-app.ps1` exercises all three tenants end to end without external accounts. Step-by-step integration runbooks live in `docs/integrations/`: [Entra ID](https://github.com/ald3nte/ScimKit/blob/main/docs/integrations/entra-id.md), [Okta](https://github.com/ald3nte/ScimKit/blob/main/docs/integrations/okta.md), and [Google Workspace](https://github.com/ald3nte/ScimKit/blob/main/docs/integrations/google-workspace.md).

## AOT and trimming

- `ScimKit` and `ScimKit.AspNetCore` declare `IsAotCompatible=true`; build treats IL2xxx/IL3xxx warnings as errors.
- Resource JSON uses reflection-free converters plus a `JsonSerializerContext`; discovery documents are built with `Utf8JsonWriter`/source-safe helpers.
- HTTP endpoints are mapped with `RequestDelegate` overloads (no runtime delegate reflection).
- `samples/ScimKit.SampleAot` is published with trimming/AOT in the verification pipeline (see [the build and operations checklist](https://github.com/ald3nte/ScimKit/blob/main/docs/operations/release-checklist.md)).
- EF Core is not AOT-compatible.

## Benchmarks (indicative)

`benchmarks/ScimKit.Benchmarks` uses BenchmarkDotNet with `[MemoryDiagnoser]`. A ShortRun smoke on .NET 10.0.16 / Intel i5-10400F (2026-12-28) measured roughly: simple filter parse 169 ns / 432 B, enterprise filter 481 ns / 832 B, `valuePath` filter 687 ns / 1512 B, parse+evaluate of a `valuePath` filter 1.45 us / 4008 B. See `docs/operations/benchmark-snapshot.md` for the command and caveats. Benchmark the project with `-f net10.0`: BenchmarkDotNet 0.15.8 does not recognize the `net11.0` runtime moniker yet.

## Known limitations (v1.0)

- No `/Bulk` (returns `501`; `bulk.supported=false`).
- No built-in OAuth/OIDC/SAML server, no hosted admin UI, no legacy .NET Framework.
- Core + enterprise user extension only; unknown attributes and unknown extension URNs are ignored on write, and explicit PATCH paths to unknown attributes return `400 invalidPath`. Custom schemas are not persisted/echoed.
- EF Core filters/sorts only the documented indexed attributes; `emails.value`, `name.*`, `members.value` and enterprise attributes return `400 invalidFilter` on EF. Use the in-memory store or evaluate in your own store if you need them.
- EF Core rejects type-mismatched filter literals (for example `active eq "true"` or `userName eq 5`) with `400 invalidFilter`. The in-memory evaluator is intentionally permissive for those cases (they simply evaluate to false/`ne` true), so tests using `ScimTestServer` may not surface a filter that a production EF store rejects.
- Custom stores that do not implement `IScimAtomicStore` fall back to delete followed by `RemoveMemberFromAllGroupsAsync`; cross-resource atomicity is only guaranteed by the built-in stores.
- Nested groups are supported (`type: "Group"`), direct self-membership is rejected; deeper cycle detection is not implemented.
- No bundled migrations, no rate limiter, no background provisioning jobs.
- `password` changes are not supported (`changePassword.supported=false`).

## Documentation

- [Documentation website](https://scimkit.codeblinders.dev/) — landing page, quick start and protocol guides (GitHub Pages).
- [API reference](https://scimkit.codeblinders.dev/docs/api/) — generated XML API documentation for all four packages.
- [Integration runbooks](https://github.com/ald3nte/ScimKit/tree/main/docs/integrations) — Entra ID, Okta and Google Workspace step-by-step setup.
- [Architecture Decision Records](https://github.com/ald3nte/ScimKit/tree/main/docs/architecture/adr) — package layout, EF Core store model, filter engine, security, PATCH/ETag, AOT and testing.
- [Build and operations checklist](https://github.com/ald3nte/ScimKit/blob/main/docs/operations/release-checklist.md) - local verification, packaging and production operation notes.
- [Live provider compatibility evidence](https://github.com/ald3nte/ScimKit/blob/main/docs/operations/live-provider-evidence.md) - verified Entra ID, Okta and Google Workspace flows and explicitly unverified items.
- [Benchmark snapshot](https://github.com/ald3nte/ScimKit/blob/main/docs/operations/benchmark-snapshot.md) — indicative filter parser/evaluator measurements.
- [1.1.0 release evidence](https://github.com/ald3nte/ScimKit/blob/main/docs/operations/release-evidence-1.1.0.md) — license model, verification results, SQL provider matrix and release checks.
- [1.0.0 release evidence](https://github.com/ald3nte/ScimKit/blob/main/docs/operations/release-evidence-1.0.0.md) — prior stable release evidence and live Paddle E2E test.

## Repository layout

```
src/ScimKit/                     Core (no external dependencies)
src/ScimKit.AspNetCore/          ASP.NET Core endpoints and auth
src/ScimKit.EntityFrameworkCore/ EF Core stores
src/ScimKit.Testing/             Test harness and scenarios
tests/ScimKit.Tests/             Unit, contract, HTTP, security, EF SQLite tests
benchmarks/ScimKit.Benchmarks/   BenchmarkDotNet benchmarks
samples/ScimKit.SampleAot/       AOT/trim publish smoke sample
samples/ScimKit.MinimalApp/      Minimal SQLite multi-provider host sample (Entra/Okta/Google tenants)
scripts/smoke-minimal-app.ps1    Local smoke test for ScimKit.MinimalApp
docs/architecture/adr/           Architecture Decision Records (ADRs)
docs/integrations/               Entra ID / Okta / Google Workspace runbooks
docs/operations/                 Build/operations checklist and benchmark snapshot
site/                            Static documentation website (GitHub Pages)
```

Local development uses the repository-local SDK pinned in `global.json` (`.NET SDK 11.0.101` builds both `net10.0` and `net11.0`):

```powershell
./install-dotnet.ps1
.\.dotnet\dotnet.exe build ScimKit.sln -c Release
.\.dotnet\dotnet.exe test tests\ScimKit.Tests\ScimKit.Tests.csproj -c Release -f net11.0
.\.dotnet\dotnet.exe test tests\ScimKit.Tests\ScimKit.Tests.csproj -c Release -f net10.0
```

## License

ScimKit uses a **source-available dual-license** model (not OSI open source):

- **Small Business License (free)** — for natural persons (personal, educational, hobby, non-commercial research and non-commercial open source) and for any company or other legal entity, together with its Affiliates, whose **Annual Gross Revenue is below USD 1,000,000**, including commercial production use. Also includes a 30-day evaluation period in any organization (including a production pilot). See [`LICENSE-SMALL-BUSINESS.md`](https://github.com/ald3nte/ScimKit/blob/main/LICENSE-SMALL-BUSINESS.md).
- **Commercial License (paid)** — required for organizations with Annual Gross Revenue **at or above USD 1,000,000**, and available voluntarily to smaller organizations that want a certificate, support, updates or Enterprise terms. Commercial Standard is **$199/year per legal entity**; Commercial Enterprise starts from **$899/year**. See [`LICENSE-COMMERCIAL.md`](https://github.com/ald3nte/ScimKit/blob/main/LICENSE-COMMERCIAL.md) and the [pricing page](https://scimkit.codeblinders.dev/pricing.html).

If you are unsure which license applies, an organization at or above USD 1,000,000 Annual Gross Revenue requires the Commercial License.

| Plan | Price | Who / how it is used | Purchase / contact |
|---|---|---|---|
| **Small Business** | Free | Individuals; organizations with Annual Gross Revenue below USD 1,000,000 (including commercial production use); 30-day evaluation in any organization (including a production pilot) | Use under [`LICENSE-SMALL-BUSINESS.md`](https://github.com/ald3nte/ScimKit/blob/main/LICENSE-SMALL-BUSINESS.md) |
| **Commercial Standard** | **$199 / year** per legal entity | Required at or above USD 1,000,000 Annual Gross Revenue; optional below. Unlimited developers, updates and email support (initial response target 2 business days) | [Buy Commercial Standard](https://scimkit.codeblinders.dev/pricing.html) or contact `sales@codeblinders.dev` |
| **Commercial Enterprise** | **From $899 / year** | Priority support (1 business day), multi-entity coverage, integration support and custom terms | [Contact sales](mailto:sales@codeblinders.dev) |

Commercial licenses are annual (12 months) with a perpetual fallback for versions delivered during the paid term; the first purchase can be refunded within 14 days. See the [pricing page](https://scimkit.codeblinders.dev/pricing.html) and [`LICENSE-COMMERCIAL.md`](https://github.com/ald3nte/ScimKit/blob/main/LICENSE-COMMERCIAL.md) for details. Licensor: CODE BLINDERS DAWID ALEJSKI, ul. Łódzka 103, 62-060 Witobel, Poland, NIP 7773396742. Purchases through Paddle checkout are processed by Paddle as merchant of record.
