# ADR-0005: PATCH, dialekty i ETag

- Status: Zaakceptowany (2026-12-28)

## Decyzja
- `ScimPatchPathParser` obsługuje pełną gramatykę `PATH` z RFC 7644 (attrPath, valuePath + opcjonalny subAttr, rozszerzenia URN, schema-only path).
- `ScimPatchEngine.Apply` działa na głębokiej kopii zasobu; błąd nie zostawia częściowych zmian. Semantyka add/replace/remove zgodnie z RFC 7644 §3.5.2 i testami kontraktowymi.
- Tolerancja dialektów: `op` i nazwy atrybutów case-insensitive, `active` jako string bool, `members` jako string/obiekt/tablica, pojedynczy obiekt dla listy zawijany w listę.
- `members` są walidowane i normalizowane w serwisie przed zapisem (tenant, istnienie, typ, display, `$ref`, brak self-reference).
- `meta.version` = weak ETag; `If-Match` porównuje tagi po normalizacji `W/` i cudzysłowów; niezgodność → 412 `invalidVers`. Brak `If-Match` = zapis bezwarunkowy z wewnętrzną kontrolą wersji między odczytem a zapisem.
- Każdy udany zapis **zmieniający treść** zasobu nadaje nową wersję; PATCH, który nie zmienia kanonicznej treści, nie zmienia `meta.version` ani `meta.lastModified` (F5).
- Brak `If-Match` nie oznacza braku kontroli współbieżności: serwis przekazuje do `ReplaceAsync` wersję odczytaną przed zapisem (dla PUT i PATCH), więc równoległy zapis przegrywa z `412 invalidVers`. `ScimKitOptions.RequireIfMatch = true` wymusza jawny nagłówek `If-Match` (brak → 412).
- Usunięcie zasobu i aktualizacja członkostw grup są jednym atomowym krokiem, gdy store implementuje `IScimAtomicStore` (robią to oba wbudowane store'y: InMemory i EF Core, w EF w jednej transakcji z execution strategy). Custom store powinien zaimplementować tę capabilities; w przeciwnym razie serwis używa dwuetapowego fallbacku.

## Konsekwencje
- Niektóre klienty wysyłające błędne ścieżki PATCH dostaną precyzyjne 400 (`invalidPath`/`noTarget`/`mutability`) zamiast cichej akceptacji.
- Klient bez `If-Match` może zostać odrzucony 412, jeśli w międzyczasie inny klient zmienił zasób — to celowe (brak cichej utraty aktualizacji).
- Przyszłe dialekty (np. Google Workspace) można dodać przez rozszerzenie normalizacji i testy.
