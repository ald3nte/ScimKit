# Runbook: Google Workspace (custom SCIM profiles, beta) → ScimKit MinimalApp

Data: 2026-12-29. Dotyczy: `samples/ScimKit.MinimalApp` (tenant `google-local`). Uruchomienie aplikacji i tunelu: `samples/ScimKit.MinimalApp/README.md`.

> **Beta:** custom SCIM profiles w Google Workspace to funkcja ograniczona (stan wiedzy: 2026-12-17). Dostępność nie jest gwarantowana. **Bramka:** najpierw skonfiguruj custom SAML app i sprawdź, czy w konsoli jest „Autoprovisioning”. Jeśli nie ma — status **BLOCKED**; poprzestań na teście symulowanym.
>
> **Live verified (2026-12, jeden tenant):** w polskim Admin Console sekcja „Automatyczna obsługa administracyjna BETA” była widoczna bez waitlisty i działała (pełny przepływ poniżej, §3). To obserwacja z jednego tenanta — dostępność bety w innych tenantach nadal nie jest gwarantowana.

## 1. Wymagania wstępne

- Konto **Google Workspace** lub **Cloud Identity** z własną **domeną** (wymagana).
- **Super admin** w konsoli Admin.
- **Custom (lub pre-integrated) SAML app** włączona dla co najmniej 1 użytkownika.
- Dostęp do **beta custom SCIM profiles** (funkcja ograniczona).
- Publiczny HTTPS (tunel) + token tenanta `google-local`:
  - w repo jest tylko **token demo** `demo-google-token-change-me-0003` (loopback, `TrustForwardedHeaders=false`); do live testu wygeneruj **losowy token ≥16 znaków** w `appsettings.Local.json` lub env (`samples/ScimKit.MinimalApp/README.md`). Demo + `TrustForwardedHeaders=true` lub nie-loopback `Urls` = fail-fast,
  - Endpoint URL: `https://<host>/scim/v2`.

## 2. Bramka dostępu (beta) — najpierw to

1. Przygotuj konto **Google Workspace** lub **Cloud Identity** z własną domeną i skonfiguruj **custom SAML app** (Admin console → Apps → Web and mobile apps → SAML app) włączoną dla ≥1 użytkownika.
2. W aplikacji SAML sprawdź, czy dostępna jest sekcja **Autoprovisioning**.
   - **Widoczne** → przejdź do §4. W live teście 2026-12 (jeden tenant, PL) sekcja była widoczna od razu po utworzeniu custom SAML app.
   - **Brak** → **BLOCKED**: funkcji nie da się włączyć; poprzestań na teście symulowanym (`ScimKit.Tests` / smoke) i udokumentuj ograniczenie.

## 3. Live verified (2026-12, jeden tenant)

Polski Admin Console, jeden tenant, domena z istniejącymi użytkownikami. Beta „Automatyczna obsługa administracyjna BETA” była widoczna od razu po utworzeniu aplikacji SAML (bez waitlisty) i działała; aplikacja testowa została po teście usunięta.

**Utworzenie aplikacji (PL):**

1. Aplikacje → Aplikacje internetowe i mobilne → Dodaj aplikację → **Dodawanie niestandardowej aplikacji SAML**.
2. Kreator wymaga tylko powłoki SAML — zastępcze ACS URL / Entity ID (np. `https://example.com/acs`, `https://example.com/entity`) są akceptowane. Po utworzeniu aplikacji na jej stronie jest sekcja **„Automatyczna obsługa administracyjna BETA”**.

**Kreator „Skonfiguruj automatyczną obsługę administracyjną” (PL):**

| Krok | Ustawienie zaobserwowane w live teście |
|---|---|
| 1. Autoryzacja aplikacji | Token dostępu = **surowy** token tenanta `google-local` (bez prefiksu `Bearer`; Google sam wysyła `Authorization: Bearer ...`) |
| 2. URL punktu końcowego | `https://<host>/scim/v2` |
| 3. Mapowania | domyślne (Username ← Basic Information > Username itd.) — zostaw bez zmian |
| 4. Zakres | opcjonalny; pusty = wszyscy użytkownicy z dostępem do aplikacji (grupy tylko filtrują użytkowników) |
| 5. Deprovisioning | np. aplikacja wyłączona/zawieszona → zawieś konto; użytkownik usunięty → trwale usuń konto. Widoczne opcje opóźnienia 24h/1d/7d/21d — twarde usunięcie może być odroczone, nie obiecuj natychmiastowego `DELETE` |
| 6. Test połączenia | najpierw wybierz użytkownika katalogu Google w „Wyszukaj użytkownika...”; „Przetestuj” wykonuje tymczasowe create/update/delete w SCIM („Sukces” dla wszystkich trzech), a „Zakończ” zapisuje |

**Aktywacja (ważne):** provisioning pozostaje nieaktywny, dopóki aplikacja nie jest włączona dla użytkowników. Najpierw **Dostęp użytkownika** → **Włączone dla wszystkich** → **Zapisz zmiany** (wcześniej „Wyłączone dla wszystkich”); dopiero potem można zaznaczyć **„Automatyczna obsługa administracyjna BETA”** (potwierdzenie „Włącz”) → status **„Aktywne” / „Synchronizacja jest aktywna”**.

**Zaobserwowany cykl życia:** istniejący użytkownicy w włączonej OU zostali utworzeni automatycznie w kilka sekund–minut (`POST` `201`); nowy użytkownik katalogu `scim.test@example.com` pojawił się w ~1–2 min; zmiana nazwiska/display name w Google wywołała `PATCH` (~20–40 s) i zaktualizowała `displayName`; zawieszenie („Zawieś konto użytkownika”) wywołało `PATCH active=false` (~15 s). Usunięcia z opcją 24h nie zweryfikowano od razu — sprawdź log synchronizacji/aplikację lub poczekaj. W logach Test Connection widać discovery `GET` i tymczasowego użytkownika testowego.

## 4. Konfiguracja Autoprovisioning

1. Admin console → **Apps** → **Web and mobile apps** → wybierz aplikację SAML → **Autoprovisioning** → **Configure**. (PL: **Aplikacje** → **Aplikacje internetowe i mobilne** → aplikacja → **Automatyczna obsługa administracyjna BETA** → **Skonfiguruj automatyczną obsługę administracyjną**.)
2. **Access token / Token dostępu:** surowy token tenanta `google-local` (bez prefiksu `Bearer`).
3. **Endpoint URL / URL punktu końcowego:** `https://<host>/scim/v2`.
4. Google wykonuje discovery przez **`GET /Schemas`** (z bearerem; ScimKit wymaga auth również na discovery).
5. Mapowanie użytkownika: **`userName` = primary email** (główny e-mail użytkownika); pozostałe atrybuty (`displayName`, `name.givenName`/`name.familyName`, `active`, `externalId`) mapuj zgodnie z kreatorem.
6. (Opcjonalnie) zakres grup: grupy **tylko filtrują, którzy użytkownicy są synchronizowani** — **nie synchronizują członkostw grup przez SCIM** (Google nie wysyła tu `POST/PATCH /Groups`).
7. Zapisz i włącz provisioning.

## 5. Test Connection

- W kreatorze (krok 6) najpierw wybierz użytkownika katalogu Google w **„Wyszukaj użytkownika...”**, potem kliknij **„Przetestuj”** / **Test Connection**. W live teście wszystkie trzy operacje pokazały **„Sukces”**.
- Google tworzy tymczasowego użytkownika testowego (**`POST /Users` musi zwrócić `201`** z `Location` i `ETag`), następnie aktualizuje go i usuwa. **Jeśli `POST` zwróci cokolwiek innego niż 201, Google pomija update i delete** — test kończy się błędem.
- ScimKit zwraca `201` na create; duplikat `userName` w tenancie → `409`. Jeśli w bazie został stary użytkownik (np. po przerwanym teście), Google dostanie `409` przy próbie create — **posprzątaj i ponów**: znajdź zasób (`GET /Users?filter=userName eq "..."`), usuń (`DELETE /Users/{id}`) albo usuń lokalny plik SQLite (świeża baza) i powtórz Test Connection.
- Po udanym teście kliknij **„Zakończ”**; następnie włącz aplikację dla użytkowników i aktywuj provisioning (patrz §3). Sama konfiguracja nie uruchamia synchronizacji.

## 6. Obsługiwane operacje i zachowanie

- **`POST`** `/Users` → `201` + `Location` + `ETag`; duplikat → `409`.
- **`GET`** `/Users`, `/Users/{id}`, filtry `userName eq ...`, `externalId eq ...`.
- **`PATCH`** `/Users/{id}` — Google używa `PATCH` (z fallbackiem `PUT` po swojej stronie, gdyby PATCH był niedostępny); ScimKit obsługuje oba.
- **`DELETE`** `/Users/{id}` → `204`, potem `404`.
- **Zawieszenie (suspend):** `PATCH`/`PUT active=false` (soft-delete/dezaktywacja; użytkownik zostaje w bazie z `active=false`).
- **Trwałe usunięcie (delete):** `DELETE /Users/{id}` — Google wysyła je **z opóźnieniem**.
- **Grupy:** brak synchronizacji członkostw przez SCIM; zakres grup w konfiguracji Google tylko filtruje użytkowników. Endpointy `/Groups` w ScimKit istnieją, ale Google ich tu nie używa.
- **`/Schemas`:** wymaga bearer tokenu; zwraca `200`.
- **`/Bulk`:** `501` (`bulk.supported=false`) — poza zakresem v1.0; Google go nie wymaga.
- **PATCH/ETag:** `active` przyjmuje bool lub string; `If-Match` z nieaktualnym ETag → `412`; PATCH bez zmian nie podbija ETag; `Remove` z `valuePath` bez dopasowania = idempotentny sukces.

## 7. Oczekiwane dowody (live test)

1. **Discovery:** `GET /Schemas` z tokenem tenanta `google-local` → `200`:

   ```powershell
   $token = '<token-tenanta-google-local>'
   $base  = 'https://<host>/scim/v2'
   (Invoke-WebRequest "$base/Schemas" -Headers @{ Authorization = "Bearer $token" }).StatusCode
   ```

2. **Test Connection** w Google = sukces (create `201` → update → delete).
3. **Logi aplikacji** — bez PII i tokenów (ScimKit domyślnie wycisza `Microsoft.AspNetCore.Hosting.Diagnostics` do `Warning`; filtry z e-mailami nie trafiają do logów).
4. **`GET /Users` z tokenem tenanta:**

   ```powershell
   $r = Invoke-RestMethod "$base/Users" -Headers @{ Authorization = "Bearer $token" }
   $r.totalResults
   $r.Resources | Select-Object id, userName, active
   ```

   Oczekiwane: `200`, `Content-Type: application/scim+json; charset=utf-8`; po włączeniu provisioningu użytkownicy w zakresie pojawiają się przez `POST` (`201`), suspend daje `active=false`, delete usuwa zasób (`GET` → `404`).
5. Opcjonalnie: zrzuty ekranu z Admin console (Autoprovisioning, Test Connection, status).

## 8. Czyszczenie

1. Usuń testowych użytkowników (w Google oraz przez `DELETE /Users/{id}` z tokenem tenanta; lub usuń lokalny plik SQLite po teście); wyłącz Autoprovisioning / usuń zakres. W live teście po zakończeniu usunięto też testową aplikację i użytkownika testowego.
2. Zatrzymaj tunel (`Ctrl+C`) i aplikację.
3. Obróć token `google-local`: nowy losowy token (≥16 znaków); dodaj go obok starego w `Tokens`, zmień Access token w Google, usuń stary. Usuń `appsettings.Local.json` / env z tokenami oraz lokalną bazę; sprawdź `git status`, aby sekrety nie trafiły do repo.
