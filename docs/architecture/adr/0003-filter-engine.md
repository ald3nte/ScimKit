# ADR-0003: Parser, ewaluacja i tłumaczenie filtrów

- Status: Zaakceptowany (2026-12-28)

## Decyzja
- Parser rekurencyjnego zstępowania na `ReadOnlySpan<char>` (bez regexów, bez alokacji pośrednich na tokeny); AST z limitami: długość 4096, głębokość 16, węzły 128, tokeny 512.
- Precedencja: `not` > `and` > `or`; nawiasy; `valuePath` (`attr[valFilter]`) jako wyrażenie boolowskie; `valFilter` pełny filtr.
- Ścieżki atrybutów: znane URN schematów rozpoznawane najdłuższym prefiksem (kropki w `2.0` nie są mylone z subatrybutem).
- Semantyka: stringi case-insensitive (`OrdinalIgnoreCase`), `ne` = atrybut istnieje i żadna wartość nie równa się literałowi, brak atrybutu → `false`, `not` neguje wynik, `valuePath` = istnieje dopasowany element.
- Ewaluacja Core działa na `ScimAttributeBag` budowanym z modeli (User, Group, elementy list) — jeden silnik dla filtrów głównych i `valFilter` w PATCH.
- EF Core tłumaczy tylko wspierany podzbiór ścieżek na wyrażenia LINQ; reszta → `invalidFilter`. Lista wspieranych ścieżek jest udokumentowana i testowana kontraktowo.

## Konsekwencje
- Ryzyko różnic semantycznych InMemory vs EF ograniczone testami kontraktowymi dla wspólnego podzbioru.
- Klienci filtrujący po nieindeksowanych atrybutach dostaną jawny błąd 400 zamiast cichego pustego wyniku.
- Literały tekstowe są porównywane bez uwzględnienia wielkości liter także w EF — przez kolumny znormalizowane w .NET (`ToLowerInvariant`), nie przez SQL `LOWER()`; dzięki temu działa to dla non-ASCII na SQLite. ID pozostaje dokładne. `sortBy` jest walidowany niezależnie od tego, czy wynik jest pusty / `count=0`.
