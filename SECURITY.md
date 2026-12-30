# Security Policy

ScimKit is a security-critical library for multi-tenant identity provisioning. Please report vulnerabilities privately and give us a reasonable opportunity to fix them before public disclosure.

## Supported versions

| Version | Supported |
| --- | --- |
| 1.x (latest minor or preview) | Yes — security fixes |
| older versions | Best effort; upgrade to the latest supported version |

## Runtime and target framework support

| Target framework | Status |
| --- | --- |
| `net10.0` | Supported |
| `net11.0` | Supported |
| `net8.0` | Not supported (out of support upstream since 2026-11-10) |
| `net9.0` | Not supported (out of support upstream since 2026-05-12) |

See the [README](README.md) for compatibility and known limitations.

## Reporting a vulnerability

**Do not open a public GitHub issue for security vulnerabilities.**

Preferred: use GitHub **private vulnerability reporting** in this repository: **Security → Report a vulnerability**. This creates a private advisory visible only to you and the maintainers.

If private reporting is unavailable, email **`security@codeblinders.dev`** with the subject `ScimKit security report`. Never send production tokens, tenant data, customer PII or private keys.

Please include:

- affected package(s) and version(s),
- .NET version and operating system,
- store in use (InMemory, EF Core/SQLite, custom),
- a minimal reproduction or proof of concept,
- impact assessment and any suggested fix,
- whether you plan to publish a write-up.

## What to expect

- Initial acknowledgement: within **2 business days**.
- Triage and severity assessment: within **5 business days**.
- Fix or mitigation for high/critical issues: target **30 days**; timelines may vary with complexity.
- Coordinated disclosure: we will agree a disclosure date with you and credit reporters unless you prefer to remain anonymous. We may request a CVE through GitHub Security Advisories.

## Scope

In scope: the `ScimKit`, `ScimKit.AspNetCore`, `ScimKit.EntityFrameworkCore` and `ScimKit.Testing` packages, the sample hosts and the source code in this repository — authentication bypasses, cross-tenant data access or leakage, token/hash timing or rotation flaws, PII leakage in logs or telemetry, filter/PATCH/projection parsing bugs with realistic denial-of-service impact, ETag/concurrency mistakes and unsafe defaults.

Out of scope: vulnerabilities in third-party services (GitHub, NuGet, Paddle, Cloudflare), issues requiring a compromised host, database or leaked production secret, missing hardening that is explicitly documented as host responsibility (TLS, WAF, rate limiting, backups), and reports without a plausible security impact.

## Safe harbour

We welcome good-faith research that follows this policy, avoids privacy violations, data destruction and disruption of services, and does not test against third-party systems or real tenant data without authorization. We will not pursue legal action for research conducted in accordance with this policy.

## Security model and defaults

- Bearer tokens are configured per tenant, hashed with SHA-256 and compared in fixed time across every configured entry; tokens are never logged or included in telemetry.
- Tenant identity comes only from the authenticated principal; cross-tenant resources are indistinguishable from missing resources (`404`).
- Request bodies, JSON depth, filters, PATCH paths/operations, page sizes and indexed string attributes are bounded by default.
- Telemetry tags contain only operation metadata and a hashed tenant ID — never filters, query strings, request bodies, IDs or PII.
- `password` is accepted for compatibility but never stored, returned or logged.
- Demo tokens in `samples/ScimKit.MinimalApp` are loopback-only and fail fast when combined with forwarded headers, Kestrel endpoint overrides or non-loopback URLs.

See the [Security & operations documentation](https://scimkit.codeblinders.dev/docs/security.html) and the README for the full model and limitations.
