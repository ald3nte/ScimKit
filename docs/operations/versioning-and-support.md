# Versioning and support policy

ScimKit follows Semantic Versioning (SemVer) for its four packages: `ScimKit`, `ScimKit.AspNetCore`, `ScimKit.EntityFrameworkCore` and `ScimKit.Testing`. All four packages are versioned and released together.

## Version format

- **Pre-release versions** (`1.0.0-preview.2`, `1.0.0-rc.1`) are for evaluation and feedback. Public APIs may change between pre-releases without compatibility guarantees.
- **Stable 1.x versions** (`1.0.0`, `1.0.1`, `1.1.0`) are covered by the compatibility rules below.
- **Major 2.0.0** is reserved for breaking changes. A major release requires migration notes in the changelog and documentation.

## Compatibility rules for 1.x

| Change type | Version bump |
|---|---|
| Bug fixes, security fixes, dependency updates, documentation, tests | Patch (`1.0.x`) |
| New backwards-compatible features or public API | Minor (`1.x.0`) |
| Breaking changes to public API or behavior | Major (`2.0.0`) |

During the `1.0.x` line, releases contain only fixes, security updates, dependency updates, tests and documentation. New public APIs and new features are added in a minor release.

Behavior changes that could surprise existing consumers are opt-in where practical, using a new option or mode with the previous behavior preserved until the next major release.

## Licensing and versions

License terms are attached to each published version. Version 1.0.0 remains under its original license terms; version 1.1.0 uses the Small Business License (free below USD 1,000,000 Annual Gross Revenue) and the Commercial License. See [LICENSE.md](../../LICENSE.md) for the current overview.

## Target frameworks

ScimKit targets:

- `net10.0` (LTS)
- `net11.0` (STS)

.NET 8 and .NET 9 are not supported. Supported target frameworks follow the Microsoft .NET support lifecycle; removal of a target framework requires a major release or a documented retirement notice with migration guidance.

## Support windows

- Security fixes are provided for the latest stable minor line and for recently published prior minor lines on a best-effort basis.
- Pre-release versions receive fixes only through a newer pre-release or the next stable release.
- Free/Small Business support is provided through GitHub Issues and is best effort, with no response-time guarantee.
- Commercial license holders receive email support according to their license tier; see [`SUPPORT.md`](../../SUPPORT.md).

## Deprecation policy

- Public APIs are not removed in a minor release.
- Deprecated APIs are marked with `[Obsolete]` and documented in the changelog.
- A deprecated API remains available for at least one minor release before removal in a major release.
- Security fixes may require changing documented behavior; such changes are called out in the changelog and release notes.

## Release cadence

- Patch releases are published when needed for bug or security fixes.
- Minor releases are published when a coherent set of features is ready and tested.
- Every release is built from a tagged commit in the public repository, passes CI on both target frameworks, and includes source symbols and source-link information.

## Support channels

- **Bugs and feature requests:** GitHub Issues (see templates).
- **Security vulnerabilities:** report privately through GitHub Security Advisories; do not open a public issue. See [`SECURITY.md`](../../SECURITY.md).
- **Commercial licensing and support:** see [`SUPPORT.md`](../../SUPPORT.md) and [pricing](https://scimkit.codeblinders.dev/pricing.html).
