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

Pull requests to `main` run `.github/workflows/benchmark-regression.yml` (`Benchmark regression (Ubuntu, net8.0)`), which executes only the `AutoMapSharp` benchmark methods (`--filter '*.AutoMapSharp'`, `ShortRun`, `net8.0`, generated code enabled). On the same `ubuntu-24.04` runner in the same job, it builds and runs the benchmark project twice — once at the PR base commit (`BASE_SHA`, checked out into a detached worktree) and once at the PR head — with byte-identical arguments, then compares the per-scenario mean execution times. The gate fails if any scenario regresses by strictly more than `15%` (exactly `15%` passes). The base commit runs first, then the head.

To reproduce the same base-vs-head comparison locally (requires the .NET 8 SDK; rerunnable — the cleanup guards make a second run work):

```sh
BASE_SHA=$(git rev-parse origin/main)
git worktree prune
git worktree remove --force artifacts/base-src >/dev/null 2>&1 || true
rm -rf artifacts/base-src artifacts/benchmarks artifacts/benchmarks-base
git worktree add --detach artifacts/base-src "$BASE_SHA"

dotnet restore artifacts/base-src/benchmarks/AutoMapSharp.Benchmarks/AutoMapSharp.Benchmarks.csproj
dotnet build artifacts/base-src/benchmarks/AutoMapSharp.Benchmarks/AutoMapSharp.Benchmarks.csproj -c Release -f net8.0 --no-restore
dotnet run -c Release -f net8.0 --no-build --project artifacts/base-src/benchmarks/AutoMapSharp.Benchmarks -- \
  --run --job short --filter '*.AutoMapSharp' --artifacts artifacts/benchmarks-base

dotnet restore benchmarks/AutoMapSharp.Benchmarks/AutoMapSharp.Benchmarks.csproj
dotnet build benchmarks/AutoMapSharp.Benchmarks/AutoMapSharp.Benchmarks.csproj -c Release -f net8.0 --no-restore
dotnet run -c Release -f net8.0 --no-build --project benchmarks/AutoMapSharp.Benchmarks -- \
  --run --job short --filter '*.AutoMapSharp' --artifacts artifacts/benchmarks

python3 scripts/check-benchmark-regression.py \
  --baseline-results-dir artifacts/benchmarks-base/results \
  --results-dir artifacts/benchmarks/results \
  --threshold-percent 15 \
  --summary-file artifacts/benchmark-regression-summary.md
```

`artifacts/` is gitignored, so the base worktree and output directories leave no git-status noise.

### Baseline Provenance and Refresh

- **Baseline file:** `docs/benchmarks/results/ci-linux-net8-baseline.json` (schema v1, `ns` units)
- **Role:** Provenance/reference only. The CI gate no longer compares against this file — it measures the base and head commits on the same runner and compares them directly. The committed baseline exists so local `--baseline` runs and the `test_load_committed_baseline` test have an honest, reviewable reference.
- **Provenance:** Captured from a real `ubuntu-24.04` x64 CI run (`net8.0`, Release, generated code enabled, BenchmarkDotNet `0.15.8`, `ShortRun`, `--filter '*.AutoMapSharp'`). The top-level `git_sha` records the exact 40-hex head commit whose code produced the numbers; the `environment` object records the runner image/CPU, resolved .NET version, and merge-ref provenance. macOS / Apple Silicon / Arm64 runs are not comparable to these numbers.
- **Refresh procedure:** To refresh the baseline after an intentional performance change or runner drift, update `docs/benchmarks/results/ci-linux-net8-baseline.json` in a dedicated reviewed PR using measurements from the `ubuntu-24.04` CI artifacts (e.g., the `artifacts/benchmarks-base` artifact uploaded by the gate), and set the top-level `git_sha` to the exact head commit whose code produced the numbers.
