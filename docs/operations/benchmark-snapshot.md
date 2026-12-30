# Benchmark snapshot (indicative)

Command (host `net10.0`; BenchmarkDotNet 0.15.8 in this repository does not recognize the `net11.0` runtime moniker):

```powershell
$env:PATH = (Resolve-Path .dotnet).Path + ';' + $env:PATH
.\.dotnet\dotnet.exe run --project benchmarks\ScimKit.Benchmarks -c Release -f net10.0 -- --filter "*FilterParserBenchmarks*" --job short
```

Environment: Windows 11, Intel Core i5-10400F (6C/12T), .NET 10.0.16, X64 RyuJIT, ShortRun (3 iterations, 3 warmups). Treat as an indicative smoke, not a rigorous performance claim.

| Method | Mean | Allocated |
|---|---:|---:|
| `ParseSimple` (`userName eq "bjensen@example.com"`) | 168.6 ns | 432 B |
| `ParseEnterprise` (enterprise manager URN + `and active eq true`) | 480.9 ns | 832 B |
| `ParseValuePath` (`emails[...]` + `and`/`or`/`co`) | 686.9 ns | 1512 B |
| `EvaluateValuePath` (parse + evaluate on a user bag) | 1445.7 ns | 4008 B |

No regular expressions are used; allocations come from AST nodes and string values (names/literals), not from intermediate token lists. The `PatchEngineBenchmarks` class is available for `dotnet run ... -- --filter "*PatchEngineBenchmarks*" --job short`; it was not part of the recorded snapshot.
