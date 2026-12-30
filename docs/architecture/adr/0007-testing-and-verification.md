# ADR-0007: Testowanie, harness i weryfikacja

- Status: Zaakceptowany (2026-12-28)

## Decyzja
- TDD: test RED → implementacja → GREEN → pełny zestaw testów.
- Poziomy testów: jednostkowe Core (parser, ewaluacja, patch, projekcja, JSON), kontraktowe store (wspólne dla InMemory i EF SQLite), HTTP integracyjne (`ScimTestServer`), scenariusze Entra/Okta/Google, bezpieczeństwo/PII, fuzz filtrów, benchmarki.
- Każda zmiana przechodzi pełny build i testy na obu target frameworkach (`net10.0` i `net11.0`); wyniki są weryfikowane przed scaleniem.
- Przegląd zmian obejmuje testy regresyjne, zgodność z RFC i wpływ na publiczne API.
- Eskalacja do ADR, gdy problem dotyczy kontraktu/semantyki wspólnej dla pakietów, a nie implementacji.
- Endpoint `/Bulk` zwraca 501; `bulk.supported=false`; test weryfikuje kontrakt.

## Konsekwencje
- Każda zmiana ma niezależny dowód w postaci testów i przeglądu.
- Testy kontraktowe utrzymują spójność zachowania pomiędzy store'em InMemory i EF Core.
