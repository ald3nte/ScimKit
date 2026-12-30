# Runbook: Microsoft Entra ID → ScimKit MinimalApp

Data: 2026-12-29. Dotyczy: `samples/ScimKit.MinimalApp` (tenant `entra-local`) i provisioningu wychodzącego z Entra ID do ScimKit. Uruchomienie aplikacji i tunelu: `samples/ScimKit.MinimalApp/README.md`.

## 1. Wymagania licencyjne

- **Entra ID Free** obsługuje automatyczny **user provisioning do aplikacji non-gallery** (live test 2026-12: Test Connection, przypisanie, create/update/deactivate użytkownika).
- **Grupy** i **provisioning logs** wymagają planu **Entra ID P1** lub wyższego. Na Free przypisanie grupy jest blokowane komunikatem o poziomie planu usługi Active Directory: „Nie można przypisywać grup z powodu poziomu planu usługi Active Directory. Do aplikacji możesz przypisać pojedynczych użytkowników.”.
- Do testu samego lifecycle użytkownika wystarcza Free; do testu grup potrzebny jest tenant z odpowiednim planem.

## 2. Wymagania wstępne

- Tenant Entra ID (Azure/M365 — patrz §1) i rola pozwalająca tworzyć aplikacje enterprise (np. Application Administrator / Global Administrator).
- Uruchomiona aplikacja MinimalApp za publicznym HTTPS (tunel) i token tenanta `entra-local`.
  - W repo jest tylko **token demo** `demo-entra-token-change-me-0001` (loopback, `TrustForwardedHeaders=false`). Do live testu wygeneruj **losowy token ≥16 znaków** i ustaw go w `appsettings.Local.json` lub zmiennymi środowiskowymi (`samples/ScimKit.MinimalApp/README.md`). Token demo + `TrustForwardedHeaders=true` lub `Urls` poza loopbackiem = aplikacja nie wystartuje (fail-fast).
  - Publiczny URL: `https://<host>/scim/v2` (np. `https://<losowy>.trycloudflare.com/scim/v2`).

## 3. Aplikacja non-gallery i provisioning

1. Entra admin center → **Enterprise applications** → **New application** → **Create your own application**.
2. Wybierz **Integrate any other application you don't find in the gallery (Non-gallery)** → **Create** (np. nazwa `ScimKit MinimalApp`).
3. Otwórz **Provisioning** („Aprowizacja użytkowników”). Od 2026-12 domyślny jest **nowy kreator** konfiguracji:
   - **Nowa konfiguracja** → **Adres URL dzierżawy** = `https://<host>/scim/v2`, **Token wpisu tajnego** = token tenanta `entra-local` (**raw token, bez prefiksu `Bearer`** — Entra sama dodaje nagłówek `Bearer`).
   - **Testuj połączenie** musi się powieść; następnie **Utwórz**.
4. **Starszy (klasyczny) interfejs** jest nadal dostępny przyciskiem „Kliknij tutaj, aby przełączyć się do starszego środowiska.” — tam działają **Provisioning Mode: Automatic**, **Tenant URL** = `https://<host>/scim/v2`, **Secret Token** = token tenanta `entra-local` → **Test Connection** → **Save**.
5. **Zmiana Base/Adres URL po utworzeniu konfiguracji (nowy kreator):** trzeba ponownie wpisać **Token wpisu tajnego**; bez tego **Testuj połączenie** kończy się błędem `Invalid bearer token` / `401`. Po ponownym wpisaniu tokenu i udanym teście zapis działa.
6. Po utworzeniu konfiguracji: **Uruchom aprowizację** → potwierdź **Tak**.
7. **Przypisanie użytkownika:** Provisioning → **Użytkownicy i grupy** → **Dodaj użytkownika/grupę** → wybierz użytkownika → **Przypisz**.
   - W Free grupy są zablokowane komunikatem: „Nie można przypisywać grup z powodu poziomu planu usługi Active Directory. Do aplikacji możesz przypisać pojedynczych użytkowników.” (grupy wymagają P1+).
8. **Szybka synchronizacja:** **Aprowizacja na żądanie** → wybierz użytkownika → **Aprowizuj** — natychmiast wypycha utworzenie/aktualizację/dezaktywację bez czekania na cykl automatyczny.

- **Test Connection (live, nowy kreator):** zweryfikowane `GET /Users` → `200` (ScimKit); endpointy grupowe działają. Jeśli w logach/teście pojawi się błąd `/Schemas/Users` lub podobnego discovery, sprawdź URL (`https://<host>/scim/v2`), token oraz tunel/forwarded headers (`TrustForwardedHeaders=true`, publiczny URL w `Location`/`meta.location`).
- Przy problemach sprawdź też logi aplikacji (bez PII).

## 4. Mapowania atrybutów

Provisioning → **Mappings** → mapowanie użytkowników:

| Atrybut Entra (source) | Atrybut SCIM (target) | Uwagi |
|---|---|---|
| `userPrincipalName` | `userName` | atrybut dopasowania (matching precedence 1) |
| `displayName` | `displayName` | |
| `IsSoftDeleted` / `!accountEnabled` (np. `Switch(...)`) | `active` | `active=false` = soft-delete/dezaktywacja; ScimKit przyjmuje bool oraz string (`"True"`/`"False"`) |
| `mail` | `emails[type eq "work"].value` | typ `work`; mapowanie 1:1 (wg dokumentacji Entra typy w multi-valued powinny być unikalne; ScimKit nie wymusza tego twardo) |
| `givenName` | `name.givenName` | |
| `surname` | `name.familyName` | |
| `jobTitle` | `title` | |
| `department` | `urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department` | rozszerzenie enterprise |
| `employeeId` | `urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:employeeId` | rozszerzenie enterprise |
| `manager` | `urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager` | rozszerzenie enterprise |

- `externalId` jest obsługiwany w filtrach, jeśli jest mapowany (opcjonalnie, np. z `objectId`); bez mapowania filtr po `externalId` nic nie znajdzie.

## 5. Wymagania SCIM pokryte przez ScimKit

- **PATCH** z operacjami `Add` / `Replace` / `Remove` (dialekt `EntraId`: `op` i nazwy atrybutów bez względu na wielkość liter, `active` jako bool lub `"True"`/`"False"`, `members` jako obiekty, listy, string ID lub pojedynczy obiekt).
- **Filtry** `eq`/`and` po `userName` i `externalId`. EF Core obsługuje tylko indeksowane atrybuty: `User` — `id`, `externalId`, `userName`, `displayName`, `active`, `meta.created`, `meta.lastModified`; `Group` — `id`, `externalId`, `displayName`, `meta.created`, `meta.lastModified`. Inne ścieżki → `400 invalidFilter`.
- **`excludedAttributes=members`** na `/Groups` (lista grup bez członków).
- **`active=false`** = soft-delete/dezaktywacja (PATCH lub PUT); `DELETE` usuwa trwale (`204`, potem `404`).
- **Unikalność:** duplikat `userName` w tenancie → `409`; ta sama wartość w innym tenancie jest dozwolona (izolacja per tenant).
- **Discovery:** `/Schemas` (oraz `/ServiceProviderConfig`, `/ResourceTypes`, `/ResourceTypes/{id}`, `/Schemas/{id}`) — z bearerem.
- **Paginacja i sortowanie:** `startIndex`, `count` (limit strony 200), `sortBy`, `sortOrder`; standardowy `ListResponse`.
- **ETag / `If-Match`:** `ETag` i `meta.version` (weak ETag); niezgodny `If-Match` → `412`; PATCH bez zmian nie podbija ETag; `GET` z `If-None-Match` → `304`.
- **PATCH `Remove` z `valuePath`:** brak dopasowania = idempotentny sukces (ważne dla retry Entra).
- **`/Bulk`:** `501` (`bulk.supported=false`) — poza zakresem v1.0; ten scenariusz Entra go nie wymaga.

## 6. Grupy (wymaga Entra ID P1+)

- Group provisioning jest dostępne dopiero z licencją **P1+**; na Free skonfigurujesz i przypiszesz tylko użytkowników (live: przypisanie grupy zablokowane komunikatem o poziomie planu usługi Active Directory).
- Wymagania po stronie ScimKit: `PATCH` (obsługiwane) i **unikalny `displayName`** w tenancie (indeks unikalny).
- Po włączeniu group provisioning: Provisioning → Settings → grupy = On, zakres przypisanych grup, mapowania `displayName` (matching) i `members` (referencje użytkowników); lista grup może być pobierana z `excludedAttributes=members`.
- Członkostwo: `POST/PATCH /Groups` z `members`; `GET /Users/{id}` zwraca `groups`; `DELETE /Users/{id}` usuwa członkostwa w tej samej transakcji i podbija ETag grupy. Członkowie są walidowani w obrębie tego samego tenanta.

## 7. Oczekiwane dowody (live test)

1. **Logi aplikacji** — bez PII i bez tokenów: ScimKit domyślnie wycisza `Microsoft.AspNetCore.Hosting.Diagnostics` do `Warning`, więc filtry z e-mailami nie trafiają do logów. Provisioning logs w Entra wymagają P1/P2 — na Free używaj logów aplikacji.
2. **`GET /Users` z tokenem tenanta `entra-local`:**

   ```powershell
   $token = '<token-tenanta-entra-local>'
   $base  = 'https://<host>/scim/v2'
   $r = Invoke-RestMethod "$base/Users" -Headers @{ Authorization = "Bearer $token" }
   $r.totalResults
   $r.Resources | Select-Object id, userName, active, externalId
   ```

   Oczekiwane: `200`, `Content-Type: application/scim+json; charset=utf-8`; po przypisaniu użytkowników do aplikacji w `Resources` są użytkownicy provisionowani przez Entra.
3. **Test Connection** = sukces (live: `GET /Users` → `200`); przypisanie 1 użytkownika + **Aprowizacja na żądanie** → **Aprowizuj**: utworzenie → `POST /Users` (`201` + `Location`, `ETag`); zmiana `displayName`/`title` → SCIM update; wyłączenie konta (**Edytuj stan włączenia konta** → odznacz **Konto włączone** → **Save**) + aprowizacja na żądanie → `active=false` w aplikacji.
4. Opcjonalnie: zrzuty ekranu z konsoli Entra (Test Connection, status provisioning) oraz `GET /Users?filter=userName eq "..."` z tokenem.

## 8. Czyszczenie

1. **Usuń testowych użytkowników/grupy:**
   - po stronie aplikacji: `DELETE /Users/{id}` / `DELETE /Groups/{id}` z tokenem tenanta (albo usuń lokalny plik SQLite, jeśli to jednorazowy test),
   - po stronie Entra: usuń testowe obiekty utworzone na potrzeby testu i odejmij przypisania w aplikacji (nie usuwaj produkcyjnych użytkowników).
2. **Zatrzymaj/wyłącz provisioning:** zatrzymaj provisioning w Entra (klasycznie **Provisioning Status: Off**). Aplikację enterprise zostaw, jeśli to tylko konfiguracja testowa bez uruchomionego provisioningu, albo usuń, jeśli była wyłącznie testowa.
3. **Zatrzymaj tunel** (`Ctrl+C` w cloudflared) i aplikację; usuń lokalną bazę danych.
4. **Obróć tokeny:** wygeneruj nowe losowe tokeny (≥16 znaków); dodaj nowy token obok starego w `Tokens` (rotacja bez przestoju), zmień Secret Token/Token wpisu tajnego w Entra, usuń stary z konfiguracji. Usuń `appsettings.Local.json` / zmienne env z tokenami; sprawdź `git status`, aby sekrety nie trafiły do repo.
