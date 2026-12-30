# Live provider compatibility evidence

Date: 2026-12-29/30. Scope: Microsoft Entra ID, Okta and Google Workspace provisioning against the `ScimKit.MinimalApp` sample host (SQLite) using dedicated test tenants and test accounts. No production tenant data or bearer tokens are included in this document.

## Summary matrix

| Provider | Plan / tier used | User create | User update | Deactivate / suspend | Hard delete | Groups | Live status |
|---|---|---|---|---|---|---|---|
| Microsoft Entra ID | Entra ID Free | Yes | Yes | Yes (`active=false`) | Yes (cleanup) | Not tested live — group assignment requires Entra ID P1 or higher | User lifecycle verified; group provisioning **unverified** |
| Okta | Integrator Free Plan | Yes | Yes | Yes | Cleanup via app/test user | Not tested live — **Push Groups unverified** | User lifecycle verified (Header Auth token must include literal `Bearer ` prefix) |
| Google Workspace | Custom SCIM profiles (beta), one tenant | Yes | Yes | Yes (`active=false`) | Yes, delayed by Google retention setting | Not supported by Google in this integration | User lifecycle verified on one tenant; availability of the beta feature is not guaranteed |

## Provider notes

### Microsoft Entra ID

- Verified with a non-gallery enterprise application: provisioning configuration, Test Connection, user assignment, create/update/deactivate and cleanup.
- The new provisioning wizard requires the Secret Token to be re-entered after changing the Base/Address URL.
- On Entra ID Free, assigning groups is blocked by the service-plan restriction. Group provisioning and provisioning logs require Entra ID P1 or higher.
- Group provisioning with P1 and live group PATCH operations remain **unverified** in this release; this is documented as a known limitation.

### Okta

- Verified with the SCIM 2.0 Test App (Header Auth): API credentials test, user lifecycle create/update/deactivate and cleanup.
- For the Header Auth test app, the API Token field must contain the literal value `Bearer <tenant-token>`; Okta sends the field unchanged as the `Authorization` header.
- Push Groups was not exercised live and remains **unverified**. The library supports the group member payload shapes used by Okta; this is covered by the local scenario harness.

### Google Workspace

- Verified in one tenant with custom SCIM profiles (beta): `/Schemas` discovery, Test Connection (temporary create/update/delete), create, update, suspend and cleanup.
- Google expects `POST /Users` to return `201` during Test Connection. A conflicting stale user returning `409` must be cleaned up before retrying.
- Google does not synchronize group memberships through SCIM in this integration; group scope only filters which users are provisioned.
- Hard deletion is delayed by Google's configured retention (for example 24h/1d/7d/21d) and should not be assumed to be immediate.
- Beta availability varies by tenant and is not guaranteed by any plan.

## Local/simulated coverage

The test suite and smoke script cover all three provider dialects without external accounts:

- `ScimScenarioRunner`: Entra ID user/group, Okta user/group, Google Workspace user lifecycle and tenant isolation.
- `scripts/smoke-minimal-app.ps1`: 188 end-to-end checks against the SQLite MinimalApp host.
- EF Core contract tests run on SQLite in the default matrix and on SQL Server/PostgreSQL in the `sql-providers` CI job.

## Unverified items before/after 1.0

- Entra ID group provisioning with P1 (live group create/update/delete).
- Okta Push Groups (live group creation and membership push).
- Multi-tenant Google Workspace beyond the single tenant used for verification.

These items are explicitly marked as unverified in release notes and documentation rather than claimed as tested.
