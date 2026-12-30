# Runbook: Okta (SCIM 2.0) → ScimKit MinimalApp

Data: 2026-12-29. Dotyczy: `samples/ScimKit.MinimalApp` (tenant `okta-local`). Uruchomienie aplikacji i tunelu: `samples/ScimKit.MinimalApp/README.md`.

## 1. Konto: Integrator Free Plan

- Rejestracja: `developer.okta.com/signup`. Plan **Integrator Free Plan** (dawniej Developer Edition) zawiera Lifecycle Management (LCM / provisioning).
- Ograniczenia planu:
  - **10 aktywnych użytkowników**, zastosowanie **non-production**,
  - **dezaktywacja organizacji po 90 dniach bez logowania** wg `org-defaults` (loguj się co <90 dni),
  - ograniczone rate limity (testuj sekwencyjnie),
  - brak wsparcia,
  - przy rejestracji wymagany **unikalny biznesowy e-mail** (część adresów/regionów jest odrzucana).

## 2. Wymagania wstępne

- Konto Okta Integrator Free Plan.
- Publiczny HTTPS do aplikacji (tunel) i token tenanta `okta-local`.
  - W repo jest tylko **token demo** `demo-okta-token-change-me-0002` (loopback, `TrustForwardedHeaders=false`). Do live testu wygeneruj **losowy token ≥16 znaków** i ustaw go w `appsettings.Local.json` lub zmiennymi środowiskowymi (`samples/ScimKit.MinimalApp/README.md`). Token demo + forwarded headers lub nie-loopback `Urls` = fail-fast.
  - Publiczny Base URL: `https://<host>/scim/v2`.

## 3. Konfiguracja aplikacji SCIM

1. W Okta Admin Console dodaj aplikację **SCIM 2.0 Test App (Header Auth)**: **Applications → Browse App Catalog → SCIM 2.0 Test App (Header Auth)** (lub użyj **custom SCIM integration** wg kreatora; ścieżka w klasycznym engine różni się).
2. W zakładce **Provisioning**:
   - **SCIM connector base URL:** `https://<host>/scim/v2`,
   - jeśli kreator pyta o unique identifier field dla użytkowników, wybierz `userName`,
   - **Supported provisioning actions:** włącz **Create Users**, **Update User Attributes**, **Deactivate Users**,
   - **API Token:** wpisz dosłownie `Bearer <token-tenanta-okta-local>` (prefiks `Bearer` + spacja + token). Okta wysyła wartość pola bez zmian jako nagłówek `Authorization` (nie dodaje `Bearer ` automatycznie); sam token bez `Bearer ` daje `401`.
3. Kliknij **Test API Credentials** — musi przejść (żądanie z nagłówkiem `Authorization: Bearer <token>` do naszego API). Przy błędzie sprawdź URL, pole **API Token** (czy zawiera `Bearer `), tunel (`TrustForwardedHeaders=true`, publiczny URL w `Location`/`meta.location`) i logi aplikacji.
4. Zapisz i włącz provisioning (Provisioning → **To App** → Enable).
5. W Free org e-mail użytkownika testowego musi używać domeny twórcy organizacji (np. tej samej domeny co e-mail przy rejestracji); aktywację użytkownika można od razu uzyskać, ustawiając hasło przy tworzeniu.

## 4. Mapowania profili

Provisioning → **To App** → **Edit** (mapowania Okta → ScimKit):

| Źródło w Okta | Atrybut SCIM | Uwagi |
|---|---|---|
| `userName` | `userName` | dopasowanie/unikalność w tenancie |
| `displayName` | `displayName` | |
| `email` | `emails[type eq "work"].value` | |
| `firstName` | `name.givenName` | |
| `lastName` | `name.familyName` | |
| status użytkownika (aktywny/dezaktywowany) | `active` | `false` = dezaktywacja (soft-delete) |
| `externalId` | `externalId` | opcjonalnie; obsługiwany w filtrach |
| enterprise (opcjonalnie) | `urn:ietf:params:scim:schemas:extension:enterprise:2.0:User` | np. `department`, `employeeId`, `manager` |

- Dialekt `Okta` w ScimKit obsługuje `PATCH` w stylu Okta: lowercase `op` (`add`/`replace`/`remove`), `active` jako bool, `members` jako obiekty, listy, string ID lub pojedynczy obiekt.
- Filtry `eq`/`and` po `userName` i `externalId` są obsługiwane. EF Core filtruje tylko indeksowane atrybuty: `User` — `id`, `externalId`, `userName`, `displayName`, `active`, `meta.created`, `meta.lastModified`; `Group` — `id`, `externalId`, `displayName`, `meta.created`, `meta.lastModified`. Inne ścieżki → `400 invalidFilter`.
- Duplikat `userName` w tenancie → `409`; ta sama wartość w innych tenantach jest dozwolona.

## 5. Push Groups (opcjonalnie)

- Zakładka **Push Groups** → **Push Groups by name** lub **by rule** → wybierz grupę.
- Wymagania po stronie ScimKit: **unikalny `displayName`** grupy w tenancie, `PATCH` na `members` (format Okta obsługiwany), `GET /Groups?excludedAttributes=members` (lista grup bez członków).
- Członkostwo jest walidowane w obrębie tenanta; `DELETE /Users/{id}` usuwa użytkownika z grup w tej samej transakcji (ETag grupy rośnie).

## 6. Oczekiwane dowody (live test)

1. **Test API Credentials** = sukces (pole **API Token** w Okta zawiera `Bearer <token>`; Okta wysyła ją bez zmian jako `Authorization`, sam token daje `401`).
2. **Logi aplikacji** — tylko bezpieczne komunikaty, bez PII i tokenów (ScimKit domyślnie wycisza `Microsoft.AspNetCore.Hosting.Diagnostics` do `Warning`; filtry z e-mailami nie trafiają do logów).
3. **`GET /Users` z tokenem tenanta `okta-local`:**

   ```powershell
   $token = '<token-tenanta-okta-local>'
   $base  = 'https://<host>/scim/v2'
   $r = Invoke-RestMethod "$base/Users" -Headers @{ Authorization = "Bearer $token" }
   $r.totalResults
   $r.Resources | Select-Object id, userName, active, externalId
   ```

   Oczekiwane: `200`, `Content-Type: application/scim+json; charset=utf-8`; przypisany w Okta użytkownik pojawia się po `POST` (`201` + `Location` + `ETag`).
4. Cykl życia: przypisz 1 użytkownika → create; zmień atrybut → `PATCH` (update); dezaktywuj → `active=false`; opcjonalnie Push Group → `POST /Groups` i członkostwo (`GET /Users/{id}` → `groups`).
5. Opcjonalnie: zrzuty ekranu z Okta (Test API Credentials, przypisania) i wynik `GET /Groups` z tokenem.

## 7. Czyszczenie

1. Usuń/oddezaktywuj testowych użytkowników i grupy Push Group w Okta; po stronie aplikacji usuń ich przez `DELETE /Users/{id}` i `DELETE /Groups/{id}` z tokenem tenanta (lub usuń lokalny plik SQLite po teście).
2. Wyłącz provisioning / usuń aplikację SCIM w Okta (Deactivate/Delete app), jeśli była tylko testowa; usuń przypisania.
3. Zatrzymaj tunel (`Ctrl+C`) i aplikację.
4. Obróć token `okta-local`: nowy losowy token (≥16 znaków); dodaj go obok starego w `Tokens`, zmień API Token w Okta, usuń stary. Usuń `appsettings.Local.json` / env z tokenami oraz lokalną bazę; sprawdź `git status`, aby sekrety nie trafiły do repo.
