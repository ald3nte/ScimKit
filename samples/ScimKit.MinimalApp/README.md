# ScimKit.MinimalApp

Minimalna aplikacja ASP.NET Core (`net10.0;net11.0`, Web SDK), która hostuje ScimKit pod `/scim/v2`, zapisuje dane w SQLite przez EF Core i obsługuje trzech tenantów-integracji obok siebie:

| Tenant | Provider | Dialekt PATCH | Token demo (tylko loopback) |
|---|---|---|---|
| `entra-local` | `EntraId` | `EntraId` | `demo-entra-token-change-me-0001` |
| `okta-local` | `Okta` | `Okta` | `demo-okta-token-change-me-0002` |
| `google-local` | `GoogleWorkspace` | `Auto` | `demo-google-token-change-me-0003` |

Mapowanie `Provider` → dialekt (bez względu na wielkość liter): `EntraId` → `EntraId`, `Okta` → `Okta`, `GoogleWorkspace` (oraz alias `Google`) / `Generic` → `Auto` (Google wymaga `PATCH` z fallbackiem `PUT`).

To **sample, nie produkcja**: SQLite + `EnsureCreated`, forwarded headers ufające wszystkim proxy i tokeny demo są wyłącznie do lokalnego testu.

## Uruchomienie lokalne

Użyj lokalnego SDK z repo (`.\.dotnet\dotnet.exe`, wersja przypięta w `global.json`; instaluje `./install-dotnet.ps1`). Systemowy `dotnet` może być za stary dla `global.json`.

```powershell
.\.dotnet\dotnet.exe run --project samples\ScimKit.MinimalApp\ScimKit.MinimalApp.csproj -f net11.0
```

- Domyślny adres: `http://127.0.0.1:5080` (`Urls` w `appsettings.json`), tylko loopback. Możesz użyć `-f net10.0` zamiast `-f net11.0`.
- Baza: `data/scimkit-minimal.db` — ścieżka względna rozwiązywana względem `ContentRootPath` (przy `--project`: `samples\ScimKit.MinimalApp\data\scimkit-minimal.db`), katalog tworzony automatycznie. Po `EnsureCreated()` ustawiany jest `PRAGMA journal_mode=WAL`, natomiast `PRAGMA busy_timeout=5000` jest stosowany na każdym otwieranym połączeniu przez `SqliteBusyTimeoutInterceptor` (PRAGMA wykonana raz działa tylko na jednym połączeniu z puli).
- Szybki test (PowerShell):

```powershell
Invoke-RestMethod http://127.0.0.1:5080/healthz
Invoke-RestMethod http://127.0.0.1:5080/scim/v2/Users -Headers @{ Authorization = "Bearer demo-entra-token-change-me-0001" }
```

## Tokeny demo i guard loopback

- Tokeny demo są **publiczne** (są w repo) i służą wyłącznie do lokalnego uruchomienia na loopbacku z `TrustForwardedHeaders=false`.
- Aplikacja **fail-fast** (non-zero exit, bez logowania tokenów): gdy używane są tokeny demo, guard wymaga jawnego loopback URL w `Urls`/`ASPNETCORE_URLS` (fail-closed — brak jawnego loopback URL też blokuje start) i odrzuca:
  - `TrustForwardedHeaders=true`,
  - konfigurację `Kestrel:Endpoints` (nadpisanie endpointów Kestrela),
  - zmienne środowiskowe portów `HTTP_PORTS`, `HTTPS_PORTS`, `ASPNETCORE_HTTP_PORTS`, `ASPNETCORE_HTTPS_PORTS`,
  - nie-loopback `Urls`/`ASPNETCORE_URLS` (np. `0.0.0.0`, `+`, `*`, publiczny host). Loopback = `localhost`, `127.0.0.1`, `::1`.
- Za token demo uznawane są wartości (po przycięciu) zaczynające się od `demo-` lub zawierające `change-me` (bez względu na wielkość liter) — nie używaj takich wartości jako prawdziwych tokenów.
- Na loopbacku z tokenami demo aplikacja startuje z warningiem w logach.
- Smoke używa losowych tokenów w testach lifecycle; tokeny demo tylko w celowych testach guardu/loopbacku.
- Tokeny nigdy nie są logowane.

## Konfiguracja

Sekcja `Scim` w `appsettings.json` (lub `appsettings.Local.json` / zmienne środowiskowe). Kolejność źródeł (od najniższego do najwyższego priorytetu): `appsettings.json` < `appsettings.{env}.json` < `appsettings.Local.json` < zmienne środowiskowe < argumenty wiersza poleceń. Zmienne środowiskowe i argumenty CLI nadpisują `appsettings.Local.json` oraz `appsettings.json`. `appsettings.Local.json` jest czytany raz przy starcie (snapshot; bez przeładowania w czasie działania).

| Klucz | Domyślnie | Znaczenie |
|---|---|---|
| `Urls` | `http://127.0.0.1:5080` | Adres nasłuchu Kestrel; z tokenami demo wyłącznie loopback |
| `Scim:BasePath` | `/scim/v2` | Bazowa ścieżka endpointów SCIM (`MapScimKit`) |
| `Scim:DatabasePath` | `data/scimkit-minimal.db` | Plik SQLite; ścieżka względna = względem `ContentRootPath`, zamieniana na absolutną; katalog tworzony przy starcie |
| `Scim:TrustForwardedHeaders` | `false` | Czy ufać `X-Forwarded-For/Host/Proto` (potrzebne za tunelem/reverse proxy, żeby `Location`, `meta.location` i `$ref` miały publiczny `https://...`). Sample ufa wszystkim proxy — tylko do testów |
| `Scim:Tenants` | 3 tenanty demo | Lista tenantów (min. 1) |
| `Scim:Tenants[].Id` | | Unikalny identyfikator tenanta |
| `Scim:Tenants[].Provider` | | `EntraId`, `Okta`, `GoogleWorkspace` (alias `Google`) lub `Generic` — bez względu na wielkość liter; `GoogleWorkspace`/`Google`/`Generic` → dialekt `Auto` |
| `Scim:Tenants[].Tokens` | | Lista tokenów Bearer tenanta (min. 1; tokeny przycinane, każdy ≥16 znaków po przycięciu; unikalne między tenantami; wiele tokenów = rotacja bez przestoju) |

Walidacja startowa (przed `Build()`; błąd walidacji/konfiguracji = non-zero exit, podobnie błędy bindingu lub I/O, tokeny nie są logowane): min. 1 tenant, unikalne `Id` (≤128 znaków), rozpoznawalny `Provider`, min. 1 token, tokeny przycinane (`Trim()`) przed walidacją i zapisywane w przyciętej postaci, każdy ≥16 znaków po przycięciu, tokeny unikalne między tenantami, niepusty `DatabasePath` i `BasePath`.

### Prawdziwe tokeny: `appsettings.Local.json` lub zmienne środowiskowe

`appsettings.Local.json` jest opcjonalny (`AddJsonFile(..., optional: true)`), ma priorytet wyższy niż `appsettings.json` i `appsettings.{env}.json`, ale niższy niż zmienne środowiskowe i argumenty CLI; jest czytany raz przy starcie (snapshot, bez reloadu) i **wpisany do `.gitignore`** (razem z `data/`). Wzór: `appsettings.Local.json.example` (ma `TrustForwardedHeaders=true` i placeholdery tokenów ≥32 znaki — podmień je na własne losowe wartości). Nie commituj sekretów.

```json
{
  "Scim": {
    "TrustForwardedHeaders": false,
    "Tenants": [
      { "Id": "entra-local",  "Provider": "EntraId",         "Tokens": ["<losowy-token-entra-min-16-znakow>"] },
      { "Id": "okta-local",   "Provider": "Okta",            "Tokens": ["<losowy-token-okta-min-16-znakow>"] },
      { "Id": "google-local", "Provider": "GoogleWorkspace", "Tokens": ["<losowy-token-google-min-16-znakow>"] }
    ]
  }
}
```

- Zachowaj kolejność/`Id` tenantów z `appsettings.json`, jeśli nadpisujesz tylko tokeny (indeksy tablicy `Tenants` muszą się zgadzać).
- Zmienne środowiskowe (i argumenty CLI) nadpisują `appsettings.Local.json` oraz `appsettings.json`, np.:

```powershell
$env:Scim__Tenants__0__Tokens__0 = '<losowy-token-entra-min-16-znakow>'
$env:Scim__Tenants__1__Tokens__0 = '<losowy-token-okta-min-16-znakow>'
$env:Scim__Tenants__2__Tokens__0 = '<losowy-token-google-min-16-znakow>'
$env:Scim__TrustForwardedHeaders = 'true'
.\.dotnet\dotnet.exe run --project samples\ScimKit.MinimalApp\ScimKit.MinimalApp.csproj -f net11.0
```

- `Scim__TrustForwardedHeaders=true` wymaga prawdziwych (nie-demo) tokenów **wszystkich** tenantów — jeśli w `appsettings.json`/`appsettings.Local.json` zostanie choć jeden token demo (np. nie nadpiszesz tokenu tenanta 1 lub 2), aplikacja się nie uruchomi. Powyższy przykład nadpisuje wszystkie trzy tokeny.
- Wiele tokenów jednego tenanta = rotacja bez przestoju: dodaj nowy token do `Tokens`, przełącz IdP, usuń stary.

## Smoke-test (bez kont zewnętrznych)

Wymagania: PowerShell 5.1+, repo-lokalny `.dotnet\dotnet.exe` (patrz wyżej) oraz `curl.exe` dostępny na `PATH`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\smoke-minimal-app.ps1
```

- Buduje Release `net11.0`, uruchamia aplikację na wolnym porcie z **losowymi tokenami** (env), świeżą bazą w `$env:TEMP` i `TrustForwardedHeaders=true`; w `finally` zabija proces; przy błędzie kończy się non-zero.
- Globalnie (przed pętlą tenantów): `401` bez/złym tokenem + `WWW-Authenticate: Bearer`, izolację tenantów (3 pary cudzych ID → `404`), `/Bulk` → `501`, `GET /` bez wycieku tokenów, `/healthz` i `/readyz` `200`.
- Dla każdego z 3 tenantów: `201` + `Location` + `ETag`, duplikat `409` (`scimType: uniqueness`), filtry `userName`/`externalId`, PATCH w dialekcie tenanta (Entra `"False"`, Okta lowercase bool, Google `displayName`), `PUT`, `If-Match` stale → `412` (`invalidVers`), PATCH no-op → ten sam ETag, `DELETE` `204` → `404`, grupę z członkiem, projekcję `groups` w `GET /Users/{id}` i kaskadę (grupa bez członka, ETag rośnie), `DELETE /Groups/{id}` `204`.
- Forwarded headers: przy `TrustForwardedHeaders=true` (`X-Forwarded-Proto: https`, `X-Forwarded-Host: public.example.test` → publiczny URL w `Location`/`meta.location`/`$ref`); przy `TrustForwardedHeaders=false` nagłówki forwarded są ignorowane.
- Guard tokenów demo (fail-closed): wymaga jawnego loopback `Urls`/`ASPNETCORE_URLS` i odrzuca `TrustForwardedHeaders=true`, `Kestrel:Endpoints`, zmienne portów `HTTP_PORTS`/`HTTPS_PORTS`/`ASPNETCORE_HTTP_PORTS`/`ASPNETCORE_HTTPS_PORTS` oraz nie-loopback adresy. Smoke-test sprawdza: demo + `TrustForwardedHeaders=true` → non-zero; nadpisanie `Kestrel:Endpoints` → non-zero; `HTTP_PORTS` → non-zero; nie-loopback `Urls` → non-zero; krótki token dopełniony białymi znakami (po przycięciu <16 znaków) → non-zero; start na loopbacku z tokenami demo → warning w logach.
- Dodatkowo walidacja, guard i precedence konfiguracji mają testy jednostkowe w `tests/ScimKit.Tests/MinimalApp/` (z katalogu głównego repo: `.\.dotnet\dotnet.exe test tests\ScimKit.Tests\ScimKit.Tests.csproj`).

## Endpointy

| Metoda | Ścieżka | Opis |
|---|---|---|
| `GET` | `/` | JSON `{ name, basePath, endpoints }` z listą ścieżek (bez tokenów) |
| `GET` | `/healthz` | `200` `ok` — żywotność procesu |
| `GET` | `/readyz` | `200` `ready` gdy baza odpowiada (`CanConnectAsync`), `503` `not ready` gdy nie |
| `*` | `/scim/v2/*` | Endpointy SCIM (`MapScimKit`): `/Users`, `/Groups`, `/ServiceProviderConfig`, `/ResourceTypes`, `/ResourceTypes/{id}`, `/Schemas`, `/Schemas/{id}`; wymagają `Authorization: Bearer <token tenanta>` |
| `*` | `/scim/v2/Bulk` | `501` (`bulk.supported=false`) — bulk poza zakresem v1.0 |

- Odpowiedzi: `Content-Type: application/scim+json; charset=utf-8`; błędy w kopercie RFC 7644 `Error` (`schemas`, `scimType`, `detail`, `status`), bez echo wartości żądania.
- `password` jest akceptowane dla zgodności, nigdy nie zapisywane ani zwracane.
- Tenant jest rozpoznawany po tokenie: ten sam `userName` w różnych tenantach jest dozwolony, a cudze ID są niewidoczne (`404`).

## Live test przez tunel (Entra ID / Okta / Google Workspace)

1. Przygotuj **prawdziwe tokeny** (losowe, ≥16 znaków) w `appsettings.Local.json` lub env i ustaw `TrustForwardedHeaders=true` (z tokenami demo aplikacja nie wystartuje):

   ```powershell
   $env:Scim__TrustForwardedHeaders = 'true'
   $env:Scim__Tenants__0__Tokens__0 = '<token-entra>'
   $env:Scim__Tenants__1__Tokens__0 = '<token-okta>'
   $env:Scim__Tenants__2__Tokens__0 = '<token-google>'
   .\.dotnet\dotnet.exe run --project samples\ScimKit.MinimalApp\ScimKit.MinimalApp.csproj -f net11.0
   ```

   Do live testu użyj świeżej bazy — `EnsureCreated` nie aktualizuje istniejącej bazy.

2. W drugim oknie uruchom darmowy tunel, np. Cloudflare Quick Tunnel:

   ```powershell
   cloudflared tunnel --url http://127.0.0.1:5080
   ```

   Skopiuj publiczny adres `https://<losowy>.trycloudflare.com`. Publiczny URL SCIM: `https://<losowy>.trycloudflare.com/scim/v2`.

   Darmowe tunele anonimowe mogą wygasać (np. Serveo ~10 min). Po wygaśnięciu utwórz nowy tunel i zaktualizuj Base URL w IdP; w nowym kreatorze Entra po zmianie URL ponownie wpisz **Token wpisu tajnego** (patrz `docs/integrations/entra-id.md`).

3. Zweryfikuj forwarding — `Location`, `meta.location` i `$ref` muszą zaczynać się od publicznego `https://<losowy>.trycloudflare.com/scim/v2/...`:

   ```powershell
   $token = '<token-entra>'
   $base  = 'https://<losowy>.trycloudflare.com/scim/v2'
   $body  = @{
     schemas     = @('urn:ietf:params:scim:schemas:core:2.0:User')
     userName    = 'test-tunnel@example.com'
     displayName = 'Test Tunnel'
     active      = $true
   } | ConvertTo-Json
   $r = Invoke-WebRequest -Method Post -Uri "$base/Users" -Headers @{ Authorization = "Bearer $token" } -ContentType 'application/scim+json' -Body $body
   $r.StatusCode        # 201
   $r.Headers.Location  # https://<losowy>.trycloudflare.com/scim/v2/Users/<id>
   ($r.Content | ConvertFrom-Json).meta.location
   ```

4. W IdP ustaw Endpoint/Tenant/Base URL = `https://<losowy>.trycloudflare.com/scim/v2` i token właściwego tenanta, a następnie wykonaj runbook:
   - Microsoft Entra ID: `docs/integrations/entra-id.md`
   - Okta: `docs/integrations/okta.md`
   - Google Workspace (beta): `docs/integrations/google-workspace.md`

5. Po teście: usuń testowe zasoby, wyłącz provisioning w IdP, zatrzymaj tunel i aplikację, obróć/usuń tokeny i lokalną bazę.

**Jeśli tunel nie przekazuje hosta:** gdy w `Location`/`meta.location` widzisz `http://127.0.0.1:5080` zamiast publicznego `https://...`, sprawdź, czy tunel wysyła `X-Forwarded-Host`/`X-Forwarded-Proto` (lub opcję przekazania hosta, np. `--http-host-header` w cloudflared) albo użyj innego tunelu (Microsoft Dev Tunnels / ngrok). Bez poprawnego publicznego URL w `Location`/`meta.location` IdP odrzuci konfigurację.

## Bezpieczeństwo i ograniczenia sample

- **SQLite + `EnsureCreated` tylko w sample:** brak migracji (istniejąca baza nie jest aktualizowana — przy zmianie modelu usuń plik DB), brak HA/backupów. Produkcja = migracje EF + PostgreSQL/SQL Server (lub inny provider).
- **`TrustForwardedHeaders=true` ufa wszystkim proxy** (`KnownIPNetworks`/`KnownProxies` wyczyszczone) — włączaj tylko jawnie do tunelu z prawdziwymi tokenami; domyślnie `false`. W produkcji ogranicz zaufane proxy.
- **Tokeny demo są publiczne** — guard blokuje ich użycie z forwarded headers, nadpisaniem endpointów Kestrela, zmiennymi portów lub bez jawnego loopback `Urls`; nigdy nie używaj ich w tunelu ani w produkcji.
- **Rotacja tokenów:** wiele tokenów na tenant w `Tokens` (dodaj nowy → przełącz IdP → usuń stary). Tokeny po przycięciu ≥16 znaków, unikalne między tenantami, nigdy nie logowane (SHA-256 + porównanie stałoczasowe w ScimKit).
- **Brak sekretów w repo:** prawdziwe tokeny tylko w `appsettings.Local.json` (gitignored) lub zmiennych środowiskowych / secret store. `data/` i `*.db*` są gitignored — usuwaj lokalną bazę po testach.
- **Logi bez PII:** ScimKit domyślnie wycisza `Microsoft.AspNetCore.Hosting.Diagnostics` do `Warning` (filtry z e-mailami nie trafiają do logów); nie loguj tokenów ani ciał żądań.
- **Brak `/Bulk`** (`501`), brak rate limitera (dodaj na hoście), brak UI/SSO.
