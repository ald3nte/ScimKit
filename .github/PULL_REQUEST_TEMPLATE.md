## Summary

Describe the change and the problem it solves.

## Checklist

- [ ] I have read [`CONTRIBUTING.md`](../CONTRIBUTING.md) and agree to the contribution terms in [`CLA.md`](../CLA.md).
- [ ] Commits are signed off (`git commit -s`) under the Developer Certificate of Origin.
- [ ] I added or updated tests for behavior changes and kept all tests green on `net10.0` and `net11.0`.
- [ ] I updated documentation (README, docs site content or XML docs) where behavior or public API changed.
- [ ] I did not commit secrets, tenant data, generated build output or local SQLite databases.
- [ ] Public API changes (if any) are intentional and documented in `PublicAPI.*.txt` / the changelog.

## Testing

- [ ] `dotnet build ScimKit.sln -c Release`
- [ ] `dotnet test tests/ScimKit.Tests/ScimKit.Tests.csproj -c Release -f net10.0`
- [ ] `dotnet test tests/ScimKit.Tests/ScimKit.Tests.csproj -c Release -f net11.0`
- [ ] `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/smoke-minimal-app.ps1`

## Notes for reviewers

Breaking changes, migration notes, security considerations or provider-specific behavior.
