# AutoMapSharp Benchmarks

BenchmarkDotNet comparisons between hand-written code, AutoMapSharp, AutoMapper 16.3.0, and Mapster 10.0.14.

## Scenarios

| Benchmark class | What it maps |
|---|---|
| `FlatMappingBenchmark` | One object with 10 primitive properties |
| `NestedMappingBenchmark` | An order with a nested customer, a nested address, and 3 order lines |
| `CollectionMappingBenchmark` | A list of 1,000 flat objects |
| `MapSourceBenchmark` | One object with a custom `MapSource` / `MapFrom` expression |

## Generated code

This project references the source generator, so the flat and nested maps run generated code. Set `AUTOMAPSHARP_DISABLE_GENERATED=1` before running to measure the compiled engine instead. A plain run prints which plan each map uses.

## Running

A plain run checks that every library produces the same output as the hand-written code, so each benchmark compares equal work:

```
dotnet run -c Release -f net8.0 --project benchmarks/AutoMapSharp.Benchmarks
```

A full run passes BenchmarkDotNet arguments after `--run`:

```
dotnet run -c Release -f net8.0 --project benchmarks/AutoMapSharp.Benchmarks -- --run --filter "*"
dotnet run -c Release -f net8.0 --project benchmarks/AutoMapSharp.Benchmarks -- --run --job short --filter "*Flat*"
```

## AutoMapper licensing

AutoMapper 15 and later are commercially licensed. Without a license key, AutoMapper logs a warning and still runs. If you have a key, set it before running:

```
export AUTOMAPPER_LICENSE_KEY="your-key"
```

Check AutoMapper's license terms before publishing comparison results.

## Results

Raw results are committed under `docs/benchmarks/results/`, one folder per run, with the machine details. The summary is in `docs/benchmarks/performance-report.md`.

## CI Regression Gate

Pull requests to `main` run `.github/workflows/benchmark-regression.yml` (`Benchmark regression (Ubuntu, net8.0)`), which executes only the `AutoMapSharp` benchmark methods (`--filter '*.AutoMapSharp'`, `ShortRun`, `net8.0`, generated code enabled) on `ubuntu-24.04` x64 and compares their mean execution times against the base commit's `docs/benchmarks/results/ci-linux-net8-baseline.json`. The gate fails if any scenario regresses by strictly more than `15%`.

To run the same benchmark filter and regression check locally:

```sh
dotnet restore benchmarks/AutoMapSharp.Benchmarks/AutoMapSharp.Benchmarks.csproj
dotnet build benchmarks/AutoMapSharp.Benchmarks/AutoMapSharp.Benchmarks.csproj -c Release -f net8.0 --no-restore
rm -rf artifacts/benchmarks
dotnet run -c Release -f net8.0 --no-build --project benchmarks/AutoMapSharp.Benchmarks -- \
  --run --job short --filter '*.AutoMapSharp' --artifacts artifacts/benchmarks
python3 scripts/check-benchmark-regression.py \
  --baseline docs/benchmarks/results/ci-linux-net8-baseline.json \
  --results-dir artifacts/benchmarks/results \
  --threshold-percent 15 \
  --summary-file artifacts/benchmark-regression-summary.md
```

Note that `docs/benchmarks/results/ci-linux-net8-baseline.json` is calibrated for `ubuntu-24.04` x64 and should not be compared directly against Apple Silicon / macOS runs.

### Baseline Provenance and Refresh

- **Baseline file:** `docs/benchmarks/results/ci-linux-net8-baseline.json` (schema v1, `ns` units)
- **Provenance:** Captured from `ubuntu-24.04` x64 CI runs (`net8.0`, Release, generated code enabled, BenchmarkDotNet `0.15.8`, `ShortRun`, `--filter '*.AutoMapSharp'`).
- **Refresh procedure:** Because the workflow materializes `ci-linux-net8-baseline.json` from the PR's base commit (`BASE_SHA`), PRs cannot self-approve a new baseline. To refresh the baseline after an intentional performance change or runner drift, update `docs/benchmarks/results/ci-linux-net8-baseline.json` in a dedicated reviewed PR using measurements from the `ubuntu-24.04` CI artifact.
