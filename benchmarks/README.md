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

Pull requests to `main` run `.github/workflows/benchmark-regression.yml` (`Benchmark regression (Ubuntu, net8.0)`), which executes only the `AutoMapSharp` benchmark methods (`--filter '*.AutoMapSharp'`, `ShortRun`, `net8.0`, generated code enabled). On the same `ubuntu-24.04` runner in the same job, it builds and runs the benchmark project twice — once at the PR base commit (`BASE_SHA`, checked out into a detached worktree) and once at the PR head — with identical measurement arguments (only the `--artifacts` output path differs), then compares the per-scenario mean execution times. The gate fails if any scenario regresses by strictly more than `15%` (exactly `15%` passes). The base commit runs first, then the head.

To reproduce the same base-vs-head comparison locally (requires the .NET 8 SDK; rerunnable — the cleanup guards make a second run work):

```sh
REPO_ROOT="$(git rev-parse --show-toplevel)"
git fetch origin main
BASE_SHA="$(git rev-parse origin/main)"
BASE_DIR="${TMPDIR:-/tmp}/automapsharp-bench-base-src"

# Rerunnable cleanup guards (worktree registrations live in .git/worktrees/, so these
# work from the repo root regardless of where BASE_DIR is).
git worktree prune
git worktree remove --force "$BASE_DIR" >/dev/null 2>&1 || true
rm -rf "$BASE_DIR" "$REPO_ROOT/artifacts/benchmarks" "$REPO_ROOT/artifacts/benchmarks-base"
git worktree add --detach "$BASE_DIR" "$BASE_SHA"

# Base measurement: CWD inside $BASE_DIR so BenchmarkDotNet's project scan
# (current directory + subfolders) sees only the base benchmark project.
cd "$BASE_DIR"
dotnet restore benchmarks/AutoMapSharp.Benchmarks/AutoMapSharp.Benchmarks.csproj
dotnet build benchmarks/AutoMapSharp.Benchmarks/AutoMapSharp.Benchmarks.csproj -c Release -f net8.0 --no-restore
dotnet run -c Release -f net8.0 --no-build --project benchmarks/AutoMapSharp.Benchmarks -- \
  --run --job short --filter '*.AutoMapSharp' --artifacts "$REPO_ROOT/artifacts/benchmarks-base"

# Head measurement + comparison from the repo root (the scan sees only the head project).
cd "$REPO_ROOT"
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

The base worktree dir now lives **outside the repo** on purpose — BenchmarkDotNet scans the CWD and its subfolders for the benchmark project file, and two matching `AutoMapSharp.Benchmarks.csproj` files under one tree break both runs; the `artifacts/` output dirs remain gitignored.

### Baseline Provenance and Refresh

- **Baseline file:** `docs/benchmarks/results/ci-linux-net8-baseline.json` (schema v1, `ns` units)
- **Role:** Provenance/reference only. The CI gate no longer compares against this file — it measures the base and head commits on the same runner and compares them directly. The committed baseline exists so local `--baseline` runs and the `test_load_committed_baseline` test have an honest, reviewable reference.
- **Provenance:** Captured from a real `ubuntu-24.04` x64 CI run (`net8.0`, Release, generated code enabled, BenchmarkDotNet `0.15.8`, `ShortRun`, `--filter '*.AutoMapSharp'`). The top-level `git_sha` records the exact 40-hex head commit whose code produced the numbers; the `environment` object records the runner image/CPU, resolved .NET version, and merge-ref provenance. macOS / Apple Silicon / Arm64 runs are not comparable to these numbers.
- **Refresh procedure:** To refresh the baseline after an intentional performance change or runner drift, update `docs/benchmarks/results/ci-linux-net8-baseline.json` in a dedicated reviewed PR using measurements from the `ubuntu-24.04` CI artifacts (e.g., the `artifacts/benchmarks-base` artifact uploaded by the gate), and set the top-level `git_sha` to the exact head commit whose code produced the numbers.
