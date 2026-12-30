# ADR-0006: JSON, source generators i AOT/trimming

- Status: Zaakceptowany (2026-12-28)

## Decyzja
- `ScimUser` i `ScimGroup` mają ręczne konwertery `JsonConverter<T>` operujące na `Utf8JsonReader`/`Utf8JsonWriter` (bez refleksji), z pomijaniem `null`, camelCase, rozszerzeniem enterprise pod URN i nigdy nie zapisywanym `password`.
- Typy kopertowe (`ScimPatchRequest`, `ScimError`, `ScimListResponse<T>`, modele discovery) serializowane przez `JsonSerializerContext` (source generation).
- `ScimKit` i `ScimKit.AspNetCore` budowane z `IsAotCompatible=true`; ostrzeżenia IL2xxx/IL3xxx traktowane jak błędy.
- EF Core nie jest deklarowany jako AOT-compatible (ograniczenia EF), ale nie wprowadza własnej refleksji poza EF.

## Konsekwencje
- Brak wsparcia dla custom konwerterów użytkownika w modelach zasobów bez modyfikacji biblioteki (custom atrybuty poza zakresem v1.0).
- Publikacja AOT/trim sample jest częścią weryfikacji końcowej.
- Zmiany w JSON muszą przechodzić testy golden (nazwy pól, kolejność nieistotna, brak `null`, brak `password`).
