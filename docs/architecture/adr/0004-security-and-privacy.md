# ADR-0004: Bezpieczeństwo, multi-tenant i prywatność telemetrii

- Status: Zaakceptowany (2026-12-28)

## Decyzja
- Scheme `ScimBearer` + polityka `ScimBearerPolicy`; nie zmieniamy domyślnych ustawień auth aplikacji.
- Tokeny konfigurowane per tenant z rotacją; walidacja przez SHA-256 + `CryptographicOperations.FixedTimeEquals` iterując po wszystkich wpisach; rozszerzalny `IScimTenantTokenValidator`.
- `tenantId` wyłącznie z principal; każda operacja store przyjmuje tenant; rekord obcego tenanta = 404.
- Body limit 1 MiB (streaming), JSON max depth 64, limity filtra i PATCH; błędy nie ujawniają danych wejściowych ani istnienia zasobów.
- Telemetria: `ActivitySource`/`Meter` `"ScimKit"`, tagi wyłącznie operacja/typ/status/`tenant.hash`/liczba operacji; nigdy token, filtr, query, body, PII ani ID. Logi bez payloadów. `ScimPiiMasker` do logów aplikacji.
- `password` nigdy nie jest serializowany, zapisywany ani zwracany.
- `AddScimKit` domyślnie dodaje filtr logowania `Microsoft.AspNetCore.Hosting.Diagnostics` → `Warning`, bo framework loguje surowe query stringi (filtry mogą zawierać PII). Opt-out: `ScimKitOptions.ReduceHostingRequestLogging = false` (wtedy aplikacja odpowiada za redakcję).

## Konsekwencje
- Rotacja tokenów wymaga restartu/konfiguracji lub własnego walidatora (dynamiczne źródła sekretów).
- Hash tenant ID w telemetrii utrudnia korelację z logami aplikacji — świadomy kompromis; aplikacja może korelować po własnym `Activity`/trace ID.
- Brak rate limitingu w bibliotece (należy do warstwy hosta, np. ASP.NET Core Rate Limiting); dokumentowane w README.
- Filtr `Microsoft.AspNetCore.Hosting.Diagnostics` działa dla całego hosta (nie tylko `/scim/*`), więc wycisza logi "Request starting" również dla innych ścieżek. Jest to świadomy kompromis privacy-by-default; aplikacje, które potrzebują tych logów, mogą ustawić `ReduceHostingRequestLogging = false` i wdrożyć własną redakcję query stringów.
