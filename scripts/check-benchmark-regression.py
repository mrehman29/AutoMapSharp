#!/usr/bin/env python3
"""Compare BenchmarkDotNet AutoMapSharp results against a baseline.

The baseline may be provided as a committed JSON file (``--baseline``) or as a
directory of base-run BenchmarkDotNet ``*-report.csv`` files
(``--baseline-results-dir``). Exactly one baseline source is required.
"""

from __future__ import annotations

import argparse
import csv
from dataclasses import dataclass
from decimal import Decimal, InvalidOperation
import json
import os
from pathlib import Path
import re
import sys

REQUIRED_SCENARIOS = (
    "FlatMappingBenchmark",
    "NestedMappingBenchmark",
    "CollectionMappingBenchmark",
    "MapSourceBenchmark",
)
REQUIRED_SCENARIO_SET = frozenset(REQUIRED_SCENARIOS)

REPORT_FILENAME_RE = re.compile(
    r"^AutoMapSharp\.Benchmarks\."
    r"(FlatMappingBenchmark|NestedMappingBenchmark|CollectionMappingBenchmark|MapSourceBenchmark)"
    r"-report\.csv$"
)
SHA_RE = re.compile(r"^[0-9a-f]{40}$")
UTC_TIMESTAMP_RE = re.compile(r"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$")
MEAN_RE = re.compile(
    r"^\+?((?:\d+)|(?:\d{1,3}(?:,\d{3})+))(?:\.(\d+))?\s+([^\s]+)$"
)

EXPECTED_BASELINE_KEYS = frozenset(
    {
        "schema_version",
        "captured_at_utc",
        "git_sha",
        "environment",
        "unit",
        "scenarios",
    }
)

UNIT_MULTIPLIERS_NS: dict[str, Decimal] = {
    "ns": Decimal("1"),
    "us": Decimal("1000"),
    "\u03bcs": Decimal("1000"),  # Greek small letter mu (U+03BC)
    "\u00b5s": Decimal("1000"),  # Micro sign (U+00B5)
    "ms": Decimal("1000000"),
    "s": Decimal("1000000000"),
}


class BenchmarkRegressionError(ValueError):
    """Raised when baseline, CSV results, or arguments are invalid."""


@dataclass(frozen=True)
class ScenarioComparison:
    scenario: str
    baseline_ns: Decimal
    current_ns: Decimal
    change_percent: Decimal
    regressed: bool


def _reject_json_constant(constant: str) -> None:
    raise BenchmarkRegressionError(f"Non-finite JSON constant is not allowed: {constant}")


def _parse_positive_decimal(value: object, label: str) -> Decimal:
    if isinstance(value, bool) or not isinstance(value, (int, float, Decimal)):
        raise BenchmarkRegressionError(f"{label} must be a finite positive JSON number")
    try:
        dec = value if isinstance(value, Decimal) else Decimal(str(value))
    except InvalidOperation as exc:
        raise BenchmarkRegressionError(f"{label} is not a valid decimal: {value}") from exc
    if not dec.is_finite() or dec <= 0:
        raise BenchmarkRegressionError(f"{label} must be finite and greater than zero")
    return dec


def load_baseline(path: Path) -> dict[str, Decimal]:
    if not path.is_file():
        raise BenchmarkRegressionError(f"Baseline file not found: {path}")
    try:
        raw_text = path.read_text(encoding="utf-8")
        data = json.loads(
            raw_text,
            parse_float=Decimal,
            parse_int=Decimal,
            parse_constant=_reject_json_constant,
        )
    except (OSError, UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise BenchmarkRegressionError(f"Invalid or unreadable baseline JSON in {path}: {exc}") from exc

    if not isinstance(data, dict):
        raise BenchmarkRegressionError("Baseline JSON root must be an object")

    missing_keys = EXPECTED_BASELINE_KEYS - data.keys()
    extra_keys = data.keys() - EXPECTED_BASELINE_KEYS
    if missing_keys or extra_keys:
        raise BenchmarkRegressionError(
            f"Baseline JSON keys mismatch; missing={sorted(missing_keys)}, extra={sorted(extra_keys)}"
        )

    schema_version = data["schema_version"]
    if isinstance(schema_version, bool) or schema_version != Decimal("1"):
        raise BenchmarkRegressionError(f"Unsupported baseline schema_version: {schema_version}")

    captured_at = data["captured_at_utc"]
    if not isinstance(captured_at, str) or not UTC_TIMESTAMP_RE.match(captured_at):
        raise BenchmarkRegressionError("Baseline captured_at_utc must match YYYY-MM-DDTHH:MM:SSZ")

    git_sha = data["git_sha"]
    if not isinstance(git_sha, str) or not SHA_RE.match(git_sha):
        raise BenchmarkRegressionError("Baseline git_sha must be 40 lowercase hex characters")

    if not isinstance(data["environment"], dict):
        raise BenchmarkRegressionError("Baseline environment must be an object")

    if data["unit"] != "ns":
        raise BenchmarkRegressionError(f"Baseline unit must be 'ns', got {data['unit']!r}")

    scenarios = data["scenarios"]
    if not isinstance(scenarios, dict):
        raise BenchmarkRegressionError("Baseline scenarios must be an object")

    if scenarios.keys() != REQUIRED_SCENARIO_SET:
        missing = sorted(REQUIRED_SCENARIO_SET - scenarios.keys())
        extra = sorted(scenarios.keys() - REQUIRED_SCENARIO_SET)
        raise BenchmarkRegressionError(
            f"Baseline scenarios mismatch; missing={missing}, extra={extra}"
        )

    parsed: dict[str, Decimal] = {}
    for name in REQUIRED_SCENARIOS:
        entry = scenarios[name]
        if not isinstance(entry, dict) or entry.keys() != {"mean_ns"}:
            raise BenchmarkRegressionError(
                f"Baseline scenario {name} must be an object with only 'mean_ns'"
            )
        parsed[name] = _parse_positive_decimal(entry["mean_ns"], f"scenarios.{name}.mean_ns")

    return parsed


def parse_mean_to_ns(raw_mean: str) -> Decimal:
    if not isinstance(raw_mean, str) or not raw_mean.strip():
        raise BenchmarkRegressionError("Mean value is empty")

    match = MEAN_RE.match(raw_mean.strip())
    if not match:
        raise BenchmarkRegressionError(f"Invalid Mean format: {raw_mean!r}")

    int_part, frac_part, unit_raw = match.groups()
    unit_key = unit_raw.lower()
    multiplier = UNIT_MULTIPLIERS_NS.get(unit_key)
    if multiplier is None:
        raise BenchmarkRegressionError(f"Unsupported Mean unit {unit_raw!r} in {raw_mean!r}")

    normalized_number = int_part.replace(",", "")
    if frac_part is not None:
        normalized_number = f"{normalized_number}.{frac_part}"

    try:
        value = Decimal(normalized_number)
    except InvalidOperation as exc:
        raise BenchmarkRegressionError(f"Invalid numeric Mean {raw_mean!r}") from exc

    if not value.is_finite() or value <= 0:
        raise BenchmarkRegressionError(f"Mean must be finite and positive, got {raw_mean!r}")

    return value * multiplier


def load_results(results_dir: Path) -> dict[str, Decimal]:
    if not results_dir.is_dir():
        raise BenchmarkRegressionError(f"Results directory not found: {results_dir}")

    try:
        report_files = sorted(
            p for p in results_dir.iterdir() if p.is_file() and p.name.endswith("-report.csv")
        )
    except OSError as exc:
        raise BenchmarkRegressionError(f"Failed to list results directory {results_dir}: {exc}") from exc
    if not report_files:
        raise BenchmarkRegressionError(f"No *-report.csv files found in {results_dir}")

    results: dict[str, Decimal] = {}
    for csv_path in report_files:
        match = REPORT_FILENAME_RE.match(csv_path.name)
        if not match:
            raise BenchmarkRegressionError(f"Unexpected benchmark report file: {csv_path.name}")
        scenario = match.group(1)
        if scenario in results:
            raise BenchmarkRegressionError(f"Duplicate report file for scenario: {scenario}")

        try:
            with csv_path.open("r", encoding="utf-8-sig", newline="") as handle:
                reader = csv.DictReader(handle)
                if not reader.fieldnames:
                    raise BenchmarkRegressionError(f"Empty CSV header in {csv_path.name}")
                if "Method" not in reader.fieldnames or "Mean" not in reader.fieldnames:
                    raise BenchmarkRegressionError(
                        f"Missing required headers ('Method', 'Mean') in {csv_path.name}"
                    )

                rows = list(reader)
        except (OSError, UnicodeDecodeError, csv.Error) as exc:
            raise BenchmarkRegressionError(
                f"Failed to read benchmark CSV {csv_path.name}: {exc}"
            ) from exc

        if len(rows) != 1:
            raise BenchmarkRegressionError(
                f"Expected exactly 1 data row in {csv_path.name}, found {len(rows)}"
            )

        row = rows[0]
        if None in row or any(v is None for v in row.values()):
            raise BenchmarkRegressionError(f"Malformed CSV row in {csv_path.name}")

        if row["Method"] != "AutoMapSharp":
            raise BenchmarkRegressionError(
                f"Expected Method 'AutoMapSharp' in {csv_path.name}, got {row['Method']!r}"
            )

        results[scenario] = parse_mean_to_ns(row["Mean"])

    missing = sorted(REQUIRED_SCENARIO_SET - results.keys())
    if missing:
        raise BenchmarkRegressionError(f"Missing benchmark report files for: {missing}")

    return results


def compare_results(
    baseline: dict[str, Decimal],
    current: dict[str, Decimal],
    threshold_percent: Decimal,
) -> list[ScenarioComparison]:
    comparisons: list[ScenarioComparison] = []
    for scenario in REQUIRED_SCENARIOS:
        base_ns = baseline[scenario]
        cur_ns = current[scenario]
        change_pct = (cur_ns / base_ns - Decimal("1")) * Decimal("100")
        regressed = change_pct > threshold_percent
        comparisons.append(
            ScenarioComparison(
                scenario=scenario,
                baseline_ns=base_ns,
                current_ns=cur_ns,
                change_percent=change_pct,
                regressed=regressed,
            )
        )
    return comparisons


def format_markdown_summary(
    comparisons: list[ScenarioComparison],
    threshold_percent: Decimal,
    baseline_source: str | None = None,
) -> str:
    any_regressed = any(c.regressed for c in comparisons)
    overall = "REGRESSION DETECTED" if any_regressed else "PASS"
    lines = [
        f"## Benchmark Regression Check ({overall})",
        "",
        f"Threshold: `+{threshold_percent:.2f}%`",
    ]
    if baseline_source is not None:
        lines.append(f"Baseline source: {baseline_source}")
    lines.append("")
    lines.append("| Scenario | Baseline (ns) | Current (ns) | Change | Threshold | Status |")
    lines.append("|---|---:|---:|---:|---:|---|")
    for item in comparisons:
        status = "REGRESSION" if item.regressed else "PASS"
        lines.append(
            f"| `{item.scenario}` | {item.baseline_ns:.2f} | {item.current_ns:.2f} | "
            f"{item.change_percent:+.2f}% | +{threshold_percent:.2f}% | {status} |"
        )
    lines.append("")
    return "\n".join(lines)


def format_bootstrap_markdown_summary(current: dict[str, Decimal]) -> str:
    lines = [
        "## Benchmark Regression Check (BOOTSTRAP VALIDATION)",
        "",
        "Initial bootstrap validation: baseline JSON schema and `ubuntu-24.04` `AutoMapSharp` CSV results are valid.",
        "",
        "| Scenario | Measured `ubuntu-24.04` `mean_ns` | Status |",
        "|---|---:|---|",
    ]
    for scenario in REQUIRED_SCENARIOS:
        lines.append(f"| `{scenario}` | {current[scenario]:.2f} | VALID |")
    lines.append("")
    return "\n".join(lines)


def format_bootstrap_stdout_report(current: dict[str, Decimal]) -> str:
    lines = [
        "Benchmark bootstrap validation (ubuntu-24.04 AutoMapSharp mean_ns):",
    ]
    for scenario in REQUIRED_SCENARIOS:
        lines.append(f"  {scenario:28s} mean_ns={current[scenario]:12.2f} ns  [VALID]")
    return "\n".join(lines)


def format_stdout_report(
    comparisons: list[ScenarioComparison],
    threshold_percent: Decimal,
    baseline_source: str | None = None,
) -> str:
    lines = [
        f"Benchmark regression check (threshold: +{threshold_percent:.2f}%):",
    ]
    if baseline_source is not None:
        lines.append(f"Baseline source: {baseline_source}")
    for item in comparisons:
        status = "REGRESSION" if item.regressed else "PASS"
        lines.append(
            f"  {item.scenario:28s} baseline={item.baseline_ns:12.2f} ns  "
            f"current={item.current_ns:12.2f} ns  change={item.change_percent:+7.2f}%  "
            f"limit=+{threshold_percent:.2f}%  [{status}]"
        )
    return "\n".join(lines)


def _write_summaries(
    markdown: str,
    summary_file: Path | None,
    step_summary_path: str | None,
) -> None:
    if summary_file is not None:
        summary_file.parent.mkdir(parents=True, exist_ok=True)
        summary_file.write_text(markdown, encoding="utf-8")

    if step_summary_path:
        target = Path(step_summary_path)
        target.parent.mkdir(parents=True, exist_ok=True)
        with target.open("a", encoding="utf-8") as handle:
            handle.write(markdown)
            if not markdown.endswith("\n"):
                handle.write("\n")


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Check BenchmarkDotNet AutoMapSharp results for performance regressions."
    )
    parser.add_argument(
        "--baseline",
        default=None,
        type=Path,
        help="Path to baseline JSON (mutually exclusive with --baseline-results-dir)",
    )
    parser.add_argument(
        "--baseline-results-dir",
        default=None,
        type=Path,
        help="Directory containing base-run BDN *-report.csv files (mutually exclusive with --baseline)",
    )
    parser.add_argument(
        "--results-dir", required=True, type=Path, help="Directory containing BDN *-report.csv files"
    )
    parser.add_argument(
        "--threshold-percent",
        default="15",
        help="Maximum allowed percentage increase before failing (default: 15)",
    )
    parser.add_argument(
        "--summary-file",
        default=None,
        type=Path,
        help="Optional path to write Markdown summary",
    )
    parser.add_argument(
        "--bootstrap-validate",
        action="store_true",
        help=(
            "Validate baseline JSON schema and benchmark CSVs, report measured mean_ns values, "
            "and exit 0 without failing on threshold comparison."
        ),
    )
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(argv)
    try:
        if (args.baseline is None) == (args.baseline_results_dir is None):
            raise BenchmarkRegressionError(
                "Provide exactly one baseline source: --baseline (JSON) or --baseline-results-dir (CSV directory)"
            )
        if args.bootstrap_validate and args.baseline_results_dir is not None:
            raise BenchmarkRegressionError(
                "--bootstrap-validate validates a --baseline JSON schema; it cannot be combined with --baseline-results-dir"
            )

        try:
            threshold = Decimal(str(args.threshold_percent))
        except InvalidOperation as exc:
            raise BenchmarkRegressionError(
                f"Invalid --threshold-percent: {args.threshold_percent!r}"
            ) from exc
        if not threshold.is_finite() or threshold < 0:
            raise BenchmarkRegressionError(
                f"--threshold-percent must be finite and non-negative, got {args.threshold_percent!r}"
            )

        if args.baseline is not None:
            baseline = load_baseline(args.baseline)
            baseline_source = f"committed baseline JSON: {args.baseline}"
        else:
            baseline = load_results(args.baseline_results_dir)
            baseline_source = f"base-run results directory: {args.baseline_results_dir}"

        current = load_results(args.results_dir)
        if args.bootstrap_validate:
            print(format_bootstrap_stdout_report(current))
            markdown = format_bootstrap_markdown_summary(current)
            _write_summaries(
                markdown,
                args.summary_file,
                os.environ.get("GITHUB_STEP_SUMMARY"),
            )
            return 0
        comparisons = compare_results(baseline, current, threshold)
    except BenchmarkRegressionError as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        error_markdown = (
            "## Benchmark Regression Check (ERROR)\n\n"
            f"- **Error:** `{exc}`\n"
        )
        try:
            _write_summaries(
                error_markdown,
                args.summary_file,
                os.environ.get("GITHUB_STEP_SUMMARY"),
            )
        except OSError as write_exc:
            print(f"ERROR: Failed to write failure summary: {write_exc}", file=sys.stderr)
        return 1

    print(format_stdout_report(comparisons, threshold, baseline_source))
    markdown = format_markdown_summary(comparisons, threshold, baseline_source)
    _write_summaries(
        markdown,
        args.summary_file,
        os.environ.get("GITHUB_STEP_SUMMARY"),
    )

    if any(item.regressed for item in comparisons):
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
