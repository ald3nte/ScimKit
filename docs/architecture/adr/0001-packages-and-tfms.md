# ADR-0001: Pakiety i target frameworks

- Status: Zaakceptowany (2026-12-28)
- Kontekst: brief produktowy, EOL .NET 8/9 (listopad 2026), środowisko z SDK 9.0.318 (niewystarczające).

## Decyzja
1. Cztery pakiety: `ScimKit` (Core), `ScimKit.AspNetCore`, `ScimKit.EntityFrameworkCore`, `ScimKit.Testing`.
2. Wszystkie projekty multi-target `net10.0;net11.0`.
3. Brak `net8.0` w v1.0. Warunkowe wsparcie `net8.0` wyłącznie w `ScimKit` (Core) rozważymy tylko przy realnym zapotrzebowaniu (EOL, brak nowych API).
4. `ScimKit` i `ScimKit.AspNetCore` deklarują `IsAotCompatible=true`; EF Core nie deklaruje AOT.
5. SDK pinowany w `global.json` do `11.0.101`; lokalny install script instaluje 11.0.101 + 10.0.405 (runtime 10 do testów `net10.0`).

## Konsekwencje
- Wymagany .NET SDK 11 do budowy (nawet dla `net10.0`), runtime 10 i 11 do testów.
- Systemowy `dotnet` < 11 nie zadziała z `global.json` — README i skrypty wskazują `.\.dotnet\dotnet.exe`.
- Brak package references w Core (tylko BCL) upraszcza audyt i AOT.
- Wersje EF Core różne per TFM (`10.0.16` / `11.0.1`) — warunkowe `PackageReference` w csproj.
