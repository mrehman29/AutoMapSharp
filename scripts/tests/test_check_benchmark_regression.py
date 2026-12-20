from __future__ import annotations

import contextlib
import csv
import importlib.util
import io
import json
import os
import sys
import tempfile
import unittest
from decimal import Decimal
from pathlib import Path
from unittest import mock

SCRIPT = Path(__file__).parents[1] / "check-benchmark-regression.py"
SPEC = importlib.util.spec_from_file_location("check_benchmark_regression", SCRIPT)
MOD = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
sys.modules[SPEC.name] = MOD
SPEC.loader.exec_module(MOD)


def make_valid_baseline(
    flat: float | str = 100.0,
    nested: float | str = 200.0,
    collection: float | str = 30000.0,
    map_source: float | str = 50.0,
) -> dict:
    return {
        "schema_version": 1,
        "captured_at_utc": "2026-12-12T00:00:00Z",
        "git_sha": "a" * 40,
        "environment": {
            "runner_image": "ubuntu-24.04",
            "architecture": "x64",
            "dotnet_sdk": "8.0.415",
            "runtime": ".NET 8.0.21",
            "benchmarkdotnet": "0.15.8",
            "job": "ShortRun",
            "filter": "*.AutoMapSharp",
            "generated_code_enabled": True,
        },
        "unit": "ns",
        "scenarios": {
            "FlatMappingBenchmark": {"mean_ns": float(flat)},
            "NestedMappingBenchmark": {"mean_ns": float(nested)},
            "CollectionMappingBenchmark": {"mean_ns": float(collection)},
            "MapSourceBenchmark": {"mean_ns": float(map_source)},
        },
    }


def write_report_csv(
    directory: Path,
    scenario: str,
    rows: list[tuple[str, str]] | None = None,
    *,
    header: str = "Method,Job,Mean,Error",
    bom: bool = False,
) -> Path:
    path = directory / f"AutoMapSharp.Benchmarks.{scenario}-report.csv"
    lines = [header]
    for method, mean in (rows if rows is not None else [("AutoMapSharp", "100.0 ns")]):
        lines.append(f'{method},ShortRun,"{mean}",1.0 ns')
    content = "\n".join(lines) + "\n"
    encoding = "utf-8-sig" if bom else "utf-8"
    path.write_text(content, encoding=encoding)
    return path


def write_all_reports(directory: Path, means: dict[str, str] | None = None) -> None:
    defaults = {
        "FlatMappingBenchmark": "100.0 ns",
        "NestedMappingBenchmark": "200.0 ns",
        "CollectionMappingBenchmark": "30.00 \u03bcs",
        "MapSourceBenchmark": "50.0 ns",
    }
    if means:
        defaults.update(means)
    for scenario, mean in defaults.items():
        write_report_csv(directory, scenario, [("AutoMapSharp", mean)])


class CheckBenchmarkRegressionTests(unittest.TestCase):
    def test_valid_four_scenarios_pass_and_write_summary(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            baseline_path = root / "baseline.json"
            baseline_path.write_text(json.dumps(make_valid_baseline()), encoding="utf-8")
            results_dir = root / "results"
            results_dir.mkdir()
            write_all_reports(results_dir)
            summary_path = root / "summary.md"
            step_summary_path = root / "step_summary.md"

            with mock.patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(step_summary_path)}):
                rc = MOD.main(
                    [
                        "--baseline",
                        str(baseline_path),
                        "--results-dir",
                        str(results_dir),
                        "--threshold-percent",
                        "15",
                        "--summary-file",
                        str(summary_path),
                    ]
                )

            self.assertEqual(rc, 0)
            summary = summary_path.read_text(encoding="utf-8")
            self.assertIn("PASS", summary)
            self.assertIn("FlatMappingBenchmark", summary)
            self.assertIn("MapSourceBenchmark", summary)
            self.assertEqual(step_summary_path.read_text(encoding="utf-8"), summary)

    def test_decimal_threshold_boundary_15_passes_and_15_0001_fails_and_writes_summary(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            baseline_path = root / "baseline.json"
            baseline_path.write_text(json.dumps(make_valid_baseline(flat=100)), encoding="utf-8")
            results_dir = root / "results"
            results_dir.mkdir()
            summary_path = root / "summary.md"
            step_summary_path = root / "step_summary.md"

            # Exact 15% passes
            write_all_reports(results_dir, {"FlatMappingBenchmark": "115 ns"})
            with mock.patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(step_summary_path)}):
                rc_pass = MOD.main(
                    [
                        "--baseline",
                        str(baseline_path),
                        "--results-dir",
                        str(results_dir),
                        "--threshold-percent",
                        "15",
                        "--summary-file",
                        str(summary_path),
                    ]
                )
            self.assertEqual(rc_pass, 0)

            # Strictly above 15% (15.0001%) fails and still writes summary & GITHUB_STEP_SUMMARY
            step_summary_path.unlink()
            write_all_reports(results_dir, {"FlatMappingBenchmark": "115.0001 ns"})
            with mock.patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(step_summary_path)}):
                rc_fail = MOD.main(
                    [
                        "--baseline",
                        str(baseline_path),
                        "--results-dir",
                        str(results_dir),
                        "--threshold-percent",
                        "15",
                        "--summary-file",
                        str(summary_path),
                    ]
                )
            self.assertEqual(rc_fail, 1)
            summary = summary_path.read_text(encoding="utf-8")
            self.assertIn("REGRESSION", summary)
            self.assertEqual(step_summary_path.read_text(encoding="utf-8"), summary)

    def test_parse_mean_units_and_thousands_grouping(self):
        self.assertEqual(MOD.parse_mean_to_ns("1,000.83 ns"), Decimal("1000.83"))
        self.assertEqual(MOD.parse_mean_to_ns("+12,345,678.5 NS"), Decimal("12345678.5"))
        self.assertEqual(MOD.parse_mean_to_ns("14,002.62 us"), Decimal("14002620.00"))
        self.assertEqual(MOD.parse_mean_to_ns("27.78 \u03bcs"), Decimal("27780.00"))  # U+03BC
        self.assertEqual(MOD.parse_mean_to_ns("27.78 \u00b5s"), Decimal("27780.00"))  # U+00B5
        self.assertEqual(MOD.parse_mean_to_ns("1.5 ms"), Decimal("1500000.0"))
        self.assertEqual(MOD.parse_mean_to_ns("2 S"), Decimal("2000000000"))

        invalid_means = [
            "",
            "   ",
            "-10 ns",
            "0 ns",
            "0.000 ns",
            "1e3 ns",
            "1.5E2 ms",
            "NaN ns",
            "Infinity ns",
            "1,00.5 ns",
            "1234,567 ns",
            ",100 ns",
            "1,000, ns",
            "100",
            "100 ps",
            "100 kb",
        ]
        for raw in invalid_means:
            with self.subTest(raw=raw):
                with self.assertRaises(MOD.BenchmarkRegressionError):
                    MOD.parse_mean_to_ns(raw)

    def test_utf8_bom_csv_supported(self):
        with tempfile.TemporaryDirectory() as tmp:
            results_dir = Path(tmp)
            for scenario in MOD.REQUIRED_SCENARIOS:
                write_report_csv(results_dir, scenario, [("AutoMapSharp", "10.5 ns")], bom=True)
            parsed = MOD.load_results(results_dir)
            self.assertEqual(parsed["FlatMappingBenchmark"], Decimal("10.5"))

    def test_missing_and_unexpected_report_files(self):
        with tempfile.TemporaryDirectory() as tmp:
            results_dir = Path(tmp)
            write_all_reports(results_dir)
            (results_dir / "AutoMapSharp.Benchmarks.MapSourceBenchmark-report.csv").unlink()
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_results(results_dir)

        with tempfile.TemporaryDirectory() as tmp:
            results_dir = Path(tmp)
            write_all_reports(results_dir)
            write_report_csv(results_dir, "ExtraBenchmark")
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_results(results_dir)

    def test_missing_and_duplicate_method_rows_and_malformed_csv(self):
        with tempfile.TemporaryDirectory() as tmp:
            results_dir = Path(tmp)
            write_all_reports(results_dir)
            # 0 data rows
            write_report_csv(results_dir, "FlatMappingBenchmark", [])
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_results(results_dir)

            # 2 data rows (duplicate)
            write_report_csv(
                results_dir,
                "FlatMappingBenchmark",
                [("AutoMapSharp", "100 ns"), ("AutoMapSharp", "101 ns")],
            )
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_results(results_dir)

            # Wrong Method
            write_report_csv(results_dir, "FlatMappingBenchmark", [("HandWritten", "100 ns")])
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_results(results_dir)

            # Missing required header
            write_report_csv(
                results_dir,
                "FlatMappingBenchmark",
                [("AutoMapSharp", "100 ns")],
                header="Method,Job,Median,Error",
            )
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_results(results_dir)

            # Malformed CSV row (fewer columns than header)
            bad_path = results_dir / "AutoMapSharp.Benchmarks.FlatMappingBenchmark-report.csv"
            bad_path.write_text("Method,Job,Mean,Error\nAutoMapSharp,ShortRun\n", encoding="utf-8")
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_results(results_dir)

    def test_baseline_schema_validation(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            missing = root / "nope.json"
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_baseline(missing)

            invalid_payloads = [
                [],
                {**make_valid_baseline(), "schema_version": 2},
                {**make_valid_baseline(), "schema_version": True},
                {**make_valid_baseline(), "unit": "us"},
                {**make_valid_baseline(), "git_sha": "short"},
                {**make_valid_baseline(), "captured_at_utc": "2026-12-12"},
                {**make_valid_baseline(), "extra": 1},
            ]
            for idx, payload in enumerate(invalid_payloads):
                with self.subTest(idx=idx):
                    p = root / f"bad_{idx}.json"
                    p.write_text(json.dumps(payload), encoding="utf-8")
                    with self.assertRaises(MOD.BenchmarkRegressionError):
                        MOD.load_baseline(p)

            # Missing scenario / extra scenario / nonpositive / NaN
            bad_scenarios = make_valid_baseline()
            del bad_scenarios["scenarios"]["MapSourceBenchmark"]
            p_missing_sc = root / "bad_missing_sc.json"
            p_missing_sc.write_text(json.dumps(bad_scenarios), encoding="utf-8")
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_baseline(p_missing_sc)

            bad_zero = make_valid_baseline(flat=0)
            p_zero = root / "bad_zero.json"
            p_zero.write_text(json.dumps(bad_zero), encoding="utf-8")
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_baseline(p_zero)

            bad_neg = make_valid_baseline(flat=-5)
            p_neg = root / "bad_neg.json"
            p_neg.write_text(json.dumps(bad_neg), encoding="utf-8")
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_baseline(p_neg)

            p_nan = root / "bad_nan.json"
            p_nan.write_text(
                json.dumps(make_valid_baseline()).replace("100.0", "NaN"), encoding="utf-8"
            )
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_baseline(p_nan)

            p_inf = root / "bad_inf.json"
            p_inf.write_text(
                json.dumps(make_valid_baseline()).replace("100.0", "Infinity"), encoding="utf-8"
            )
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_baseline(p_inf)

    def test_plus_10_percent_passes(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            baseline_path = root / "baseline.json"
            baseline_path.write_text(json.dumps(make_valid_baseline(flat=100)), encoding="utf-8")
            results_dir = root / "results"
            results_dir.mkdir()
            write_all_reports(results_dir, {"FlatMappingBenchmark": "110.0 ns"})
            summary_path = root / "summary.md"

            rc = MOD.main(
                [
                    "--baseline",
                    str(baseline_path),
                    "--results-dir",
                    str(results_dir),
                    "--threshold-percent",
                    "15",
                    "--summary-file",
                    str(summary_path),
                ]
            )

            self.assertEqual(rc, 0)
            summary = summary_path.read_text(encoding="utf-8")
            self.assertIn("PASS", summary)
            self.assertIn("+10.00%", summary)

    def test_invalid_threshold_percent_returns_1(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            baseline_path = root / "baseline.json"
            baseline_path.write_text(json.dumps(make_valid_baseline()), encoding="utf-8")
            results_dir = root / "results"
            results_dir.mkdir()
            write_all_reports(results_dir)

            for raw_threshold in ("-1", "NaN", "abc"):
                with self.subTest(threshold=raw_threshold):
                    stderr = io.StringIO()
                    with contextlib.redirect_stderr(stderr):
                        rc = MOD.main(
                            [
                                "--baseline",
                                str(baseline_path),
                                "--results-dir",
                                str(results_dir),
                                "--threshold-percent",
                                raw_threshold,
                            ]
                        )
                    self.assertEqual(rc, 1)
                    self.assertIn("ERROR:", stderr.getvalue())

    def test_load_committed_baseline(self):
        committed_baseline = (
            Path(__file__).parents[2]
            / "docs"
            / "benchmarks"
            / "results"
            / "ci-linux-net8-baseline.json"
        )
        loaded = MOD.load_baseline(committed_baseline)
        self.assertEqual(set(loaded.keys()), set(MOD.REQUIRED_SCENARIOS))
        for scenario, mean_ns in loaded.items():
            with self.subTest(scenario=scenario):
                self.assertIsInstance(mean_ns, Decimal)
                self.assertGreater(mean_ns, Decimal("0"))

    def test_io_unicode_and_csv_errors_raise_benchmark_regression_error(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            bad_utf8_baseline = root / "bad_utf8.json"
            bad_utf8_baseline.write_bytes(b"\xff\xfe\x00")
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_baseline(bad_utf8_baseline)

            valid_baseline = root / "valid.json"
            valid_baseline.write_text(json.dumps(make_valid_baseline()), encoding="utf-8")
            with mock.patch.object(Path, "read_text", side_effect=OSError("disk read failed")):
                with self.assertRaises(MOD.BenchmarkRegressionError):
                    MOD.load_baseline(valid_baseline)

            results_dir = root / "results"
            results_dir.mkdir()
            write_all_reports(results_dir)
            flat_csv = results_dir / "AutoMapSharp.Benchmarks.FlatMappingBenchmark-report.csv"

            flat_csv.write_bytes(b"\xff\xfe\x00")
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_results(results_dir)

            flat_csv.write_bytes(b"Method,Job,Mean,Error\nAutoMapSharp,ShortRun,100 ns,1 ns\n\x00")
            with self.assertRaises(MOD.BenchmarkRegressionError):
                MOD.load_results(results_dir)

            write_all_reports(results_dir)
            with mock.patch.object(Path, "open", side_effect=OSError("permission denied")):
                with self.assertRaises(MOD.BenchmarkRegressionError):
                    MOD.load_results(results_dir)

            with mock.patch.object(csv, "DictReader", side_effect=csv.Error("bad csv")):
                with self.assertRaises(MOD.BenchmarkRegressionError):
                    MOD.load_results(results_dir)

    def test_main_writes_diagnostic_summary_on_benchmark_regression_error(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            missing_baseline = root / "missing.json"
            results_dir = root / "results"
            results_dir.mkdir()
            summary_path = root / "summary.md"
            step_summary_path = root / "step_summary.md"

            stderr = io.StringIO()
            with mock.patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(step_summary_path)}):
                with contextlib.redirect_stderr(stderr):
                    rc = MOD.main(
                        [
                            "--baseline",
                            str(missing_baseline),
                            "--results-dir",
                            str(results_dir),
                            "--summary-file",
                            str(summary_path),
                        ]
                    )

            self.assertEqual(rc, 1)
            self.assertIn("ERROR:", stderr.getvalue())
            summary = summary_path.read_text(encoding="utf-8")
            self.assertIn("ERROR", summary)
            self.assertIn("Baseline file not found", summary)
            self.assertEqual(step_summary_path.read_text(encoding="utf-8"), summary)

    def test_bootstrap_validate_mode(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            # Placeholder baseline with 10 ns would fail normal >15% check against 100 ns,
            # but --bootstrap-validate must exit 0 after validating schema and 4 CSVs.
            baseline_path = root / "baseline.json"
            baseline_path.write_text(json.dumps(make_valid_baseline(flat=10)), encoding="utf-8")
            results_dir = root / "results"
            results_dir.mkdir()
            write_all_reports(results_dir, {"FlatMappingBenchmark": "100.0 ns"})
            summary_path = root / "summary.md"
            step_summary_path = root / "step_summary.md"

            stdout = io.StringIO()
            with mock.patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(step_summary_path)}):
                with contextlib.redirect_stdout(stdout):
                    rc = MOD.main(
                        [
                            "--baseline",
                            str(baseline_path),
                            "--results-dir",
                            str(results_dir),
                            "--summary-file",
                            str(summary_path),
                            "--bootstrap-validate",
                        ]
                    )

            self.assertEqual(rc, 0)
            self.assertIn("ubuntu-24.04", stdout.getvalue())
            self.assertIn("100.00", stdout.getvalue())
            summary = summary_path.read_text(encoding="utf-8")
            self.assertIn("BOOTSTRAP VALIDATION", summary)
            self.assertIn("ubuntu-24.04", summary)
            self.assertIn("100.00", summary)
            self.assertIn("VALID", summary)
            self.assertEqual(step_summary_path.read_text(encoding="utf-8"), summary)

            # Invalid CSV (missing one file) still fails with exit 1
            (results_dir / "AutoMapSharp.Benchmarks.MapSourceBenchmark-report.csv").unlink()
            step_summary_path.unlink()
            stderr = io.StringIO()
            with mock.patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(step_summary_path)}):
                with contextlib.redirect_stderr(stderr):
                    rc_bad_csv = MOD.main(
                        [
                            "--baseline",
                            str(baseline_path),
                            "--results-dir",
                            str(results_dir),
                            "--summary-file",
                            str(summary_path),
                            "--bootstrap-validate",
                        ]
                    )
            self.assertEqual(rc_bad_csv, 1)
            self.assertIn("ERROR", summary_path.read_text(encoding="utf-8"))

            # Invalid baseline schema still fails with exit 1
            write_all_reports(results_dir)
            baseline_path.write_text(
                json.dumps({**make_valid_baseline(), "unit": "us"}), encoding="utf-8"
            )
            step_summary_path.unlink()
            stderr = io.StringIO()
            with mock.patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(step_summary_path)}):
                with contextlib.redirect_stderr(stderr):
                    rc_bad_schema = MOD.main(
                        [
                            "--baseline",
                            str(baseline_path),
                            "--results-dir",
                            str(results_dir),
                            "--summary-file",
                            str(summary_path),
                            "--bootstrap-validate",
                        ]
                    )
            self.assertEqual(rc_bad_schema, 1)
            self.assertIn("ERROR", summary_path.read_text(encoding="utf-8"))

    def test_baseline_results_dir_mode_passes_within_threshold(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            base_dir = root / "base-results"
            base_dir.mkdir()
            write_all_reports(base_dir)  # 100 / 200 / 30000 / 50 ns
            results_dir = root / "results"
            results_dir.mkdir()
            write_all_reports(
                results_dir,
                {
                    "FlatMappingBenchmark": "110 ns",
                    "NestedMappingBenchmark": "220 ns",
                    "CollectionMappingBenchmark": "33.00 \u03bcs",
                    "MapSourceBenchmark": "55 ns",
                },
            )
            summary_path = root / "summary.md"
            step_summary_path = root / "step_summary.md"

            stdout = io.StringIO()
            with mock.patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(step_summary_path)}):
                with contextlib.redirect_stdout(stdout):
                    rc = MOD.main(
                        [
                            "--baseline-results-dir",
                            str(base_dir),
                            "--results-dir",
                            str(results_dir),
                            "--threshold-percent",
                            "15",
                            "--summary-file",
                            str(summary_path),
                        ]
                    )

            self.assertEqual(rc, 0)
            stdout_text = stdout.getvalue()
            self.assertIn("PASS", stdout_text)
            self.assertIn("Baseline source: base-run results directory:", stdout_text)
            self.assertIn("FlatMappingBenchmark", stdout_text)
            self.assertIn("MapSourceBenchmark", stdout_text)
            summary = summary_path.read_text(encoding="utf-8")
            self.assertIn("PASS", summary)
            self.assertIn("Baseline source: base-run results directory:", summary)
            self.assertIn("FlatMappingBenchmark", summary)
            self.assertEqual(step_summary_path.read_text(encoding="utf-8"), summary)

    def test_baseline_results_dir_threshold_boundary(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            base_dir = root / "base-results"
            base_dir.mkdir()
            write_all_reports(base_dir)  # flat = 100 ns
            results_dir = root / "results"
            results_dir.mkdir()
            summary_path = root / "summary.md"

            # Exactly 15% passes
            write_all_reports(results_dir, {"FlatMappingBenchmark": "115 ns"})
            rc_pass = MOD.main(
                [
                    "--baseline-results-dir",
                    str(base_dir),
                    "--results-dir",
                    str(results_dir),
                    "--threshold-percent",
                    "15",
                    "--summary-file",
                    str(summary_path),
                ]
            )
            self.assertEqual(rc_pass, 0)

            # Strictly above 15% (15.0001%) fails
            write_all_reports(results_dir, {"FlatMappingBenchmark": "115.0001 ns"})
            rc_fail = MOD.main(
                [
                    "--baseline-results-dir",
                    str(base_dir),
                    "--results-dir",
                    str(results_dir),
                    "--threshold-percent",
                    "15",
                    "--summary-file",
                    str(summary_path),
                ]
            )
            self.assertEqual(rc_fail, 1)
            summary = summary_path.read_text(encoding="utf-8")
            self.assertIn("REGRESSION", summary)

    def test_baseline_results_dir_reachable_errors(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            results_dir = root / "results"
            results_dir.mkdir()
            write_all_reports(results_dir)
            summary_path = root / "summary.md"

            def run_base(base_arg: Path) -> tuple[int, str]:
                stderr = io.StringIO()
                with contextlib.redirect_stderr(stderr):
                    rc = MOD.main(
                        [
                            "--baseline-results-dir",
                            str(base_arg),
                            "--results-dir",
                            str(results_dir),
                            "--threshold-percent",
                            "15",
                            "--summary-file",
                            str(summary_path),
                        ]
                    )
                return rc, stderr.getvalue()

            # Missing directory
            rc, stderr = run_base(root / "missing")
            self.assertEqual(rc, 1)
            self.assertIn("ERROR:", stderr)
            self.assertIn("Results directory not found", stderr)
            self.assertIn("ERROR", summary_path.read_text(encoding="utf-8"))

            # Empty directory (no *-report.csv)
            empty_dir = root / "empty"
            empty_dir.mkdir()
            rc, stderr = run_base(empty_dir)
            self.assertEqual(rc, 1)
            self.assertIn("No *-report.csv files found", stderr)

            # One of the four scenarios missing
            partial_dir = root / "partial"
            partial_dir.mkdir()
            write_all_reports(partial_dir)
            (partial_dir / "AutoMapSharp.Benchmarks.MapSourceBenchmark-report.csv").unlink()
            rc, stderr = run_base(partial_dir)
            self.assertEqual(rc, 1)
            self.assertIn("Missing benchmark report files", stderr)

            # Unexpected report filename
            extra_dir = root / "extra"
            extra_dir.mkdir()
            write_all_reports(extra_dir)
            write_report_csv(extra_dir, "ExtraBenchmark")
            rc, stderr = run_base(extra_dir)
            self.assertEqual(rc, 1)
            self.assertIn("Unexpected benchmark report file", stderr)

            # File path passed instead of a directory
            file_path = root / "file.csv"
            file_path.write_text("not-a-dir", encoding="utf-8")
            rc, stderr = run_base(file_path)
            self.assertEqual(rc, 1)
            self.assertIn("Results directory not found", stderr)

            # Duplicate data rows in one base CSV
            dup_dir = root / "dup"
            dup_dir.mkdir()
            write_all_reports(dup_dir)
            write_report_csv(
                dup_dir,
                "FlatMappingBenchmark",
                [("AutoMapSharp", "100 ns"), ("AutoMapSharp", "101 ns")],
            )
            rc, stderr = run_base(dup_dir)
            self.assertEqual(rc, 1)
            self.assertIn("Expected exactly 1 data row", stderr)

            # Unsupported unit
            badunit_dir = root / "badunit"
            badunit_dir.mkdir()
            write_all_reports(badunit_dir, {"FlatMappingBenchmark": "100 ps"})
            rc, stderr = run_base(badunit_dir)
            self.assertEqual(rc, 1)
            self.assertIn("Unsupported Mean unit", stderr)

    def test_baseline_source_flags_mutual_exclusivity(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            baseline_path = root / "baseline.json"
            baseline_path.write_text(json.dumps(make_valid_baseline()), encoding="utf-8")
            base_dir = root / "base-results"
            base_dir.mkdir()
            write_all_reports(base_dir)
            results_dir = root / "results"
            results_dir.mkdir()
            write_all_reports(results_dir)

            def run(args: list[str]) -> tuple[int, str]:
                stderr = io.StringIO()
                with contextlib.redirect_stderr(stderr):
                    rc = MOD.main(args)
                return rc, stderr.getvalue()

            # Both flags set
            rc, stderr = run(
                [
                    "--baseline",
                    str(baseline_path),
                    "--baseline-results-dir",
                    str(base_dir),
                    "--results-dir",
                    str(results_dir),
                ]
            )
            self.assertEqual(rc, 1)
            self.assertIn("ERROR:", stderr)
            self.assertIn("exactly one baseline source", stderr)

            # Neither flag set
            rc, stderr = run(["--results-dir", str(results_dir)])
            self.assertEqual(rc, 1)
            self.assertIn("ERROR:", stderr)
            self.assertIn("exactly one baseline source", stderr)

            # --bootstrap-validate with --baseline-results-dir
            rc, stderr = run(
                [
                    "--bootstrap-validate",
                    "--baseline-results-dir",
                    str(base_dir),
                    "--results-dir",
                    str(results_dir),
                ]
            )
            self.assertEqual(rc, 1)
            self.assertIn("ERROR:", stderr)
            self.assertIn("cannot be combined", stderr)

    def test_baseline_results_dir_unit_parsing(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            base_dir = root / "base-results"
            base_dir.mkdir()
            # Collection default is "30.00 μs" (U+03BC); proves load_results reuse parses it to 30000 ns
            write_all_reports(base_dir)
            results_dir = root / "results"
            results_dir.mkdir()
            write_all_reports(results_dir)  # identical means
            summary_path = root / "summary.md"

            rc = MOD.main(
                [
                    "--baseline-results-dir",
                    str(base_dir),
                    "--results-dir",
                    str(results_dir),
                    "--threshold-percent",
                    "15",
                    "--summary-file",
                    str(summary_path),
                ]
            )
            self.assertEqual(rc, 0)
            summary = summary_path.read_text(encoding="utf-8")
            self.assertIn("30000.00", summary)
            self.assertIn("+0.00%", summary)


if __name__ == "__main__":
    unittest.main()
