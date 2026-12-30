# ADR-0002: Kontrakt store i model EF Core

- Status: Zaakceptowany (2026-12-28)

## Kontekst
Potrzebujemy wymiennych store'ów (in-memory w testach, EF Core w produkcji) bez wyciekania szczegółów persystencji do warstwy HTTP. Duże grupy nie mogą być ładowane do change trackera w całości. Multi-tenant musi być wymuszony w każdym zapytaniu.

## Decyzja
- `IScimUserStore` / `IScimGroupStore` operują na odłączonych modelach domenowych i `ScimTenantContext`; każda metoda przyjmuje tenant.
- PATCH jest aplikowany w Core (`ScimPatchEngine`), a store otrzymuje kompletny, zwalidowany zamiennik (`ReplaceAsync`) + `ScimVersionPrecondition`. Store odpowiada za atomowy zapis, wersjonowanie i konflikt.
- EF Core używa modelu hybrydowego: kolumny indeksowane (tenant, id, nazwy, externalId, active, daty, version) + `DataJson` z kanonicznym SCIM JSON; członkostwa grup w osobnej tabeli. Dodatkowo przechowywane są kolumny znormalizowane (`UserNameNormalized`, `DisplayNameNormalized`, `ExternalIdNormalized` — `ToLowerInvariant()` w .NET), aby porównania bez uwzględnienia wielkości liter były poprawne także dla znaków non-ASCII (SQLite `LOWER()` jest tylko ASCII).
- `ReplaceAsync` grupy ładuje lekkie projekcje członków (`MemberId`, `MemberType`, `Display`, `AsNoTracking`), wykonuje `ExecuteDeleteAsync` dla usuniętych, `ExecuteUpdateAsync` dla zmienionych `display`/`type` członków zachowanych i `AddRange` dla dodanych. Wiersz grupy jest śledzony, kolekcja członków nigdy nie jest ładowana do change trackera.
- Operacje transakcyjne (Create/Replace grupy, `RemoveMemberFromAllGroupsAsync`, atomowe usuwanie) są wykonywane wewnątrz `Database.CreateExecutionStrategy()`, więc działają z `EnableRetryOnFailure()`.
- Usuwanie użytkownika/grupy i czyszczenie członkostw jest jednym unitem przez opcjonalny interfejs `IScimAtomicStore` (implementowany przez store EF i InMemory). Custom store bez niego używa fallbacku dwuetapowego.
- Brak global query filters; każdy dostęp do EF ma jawny predykat `TenantId`.

## Konsekwencje
- Filtr EF musi tłumaczyć AST na predykaty kolumn; nieobsługiwane atrybuty (np. `emails.value`) zwracają 400 `invalidFilter`. InMemory ewaluuje pełny model.
- Spójność danych między `DataJson` a kolumnami utrzymuje store (kolumny są nadrzędne przy odczycie).
- Brak migracji w pakiecie: konsument wywołuje `ApplyScimKitModel()` i generuje własne migracje.
- Transakcja przy zapisie grupy jest wymagana, by `ExecuteDeleteAsync` i zmiana wiersza były atomowe.
