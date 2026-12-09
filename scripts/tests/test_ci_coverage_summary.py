import importlib.util
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).parents[1] / "ci-coverage-summary.py"
SPEC = importlib.util.spec_from_file_location("coverage_summary", SCRIPT)
SUMMARY = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(SUMMARY)


class CoverageSummaryTests(unittest.TestCase):
    def make_complete_results(self, root, hits, line_total=10, packages=True):
        for mode in SUMMARY.MODES:
            for tfm in SUMMARY.TFMS:
                base = Path(root) / mode / tfm
                (base / "trx").mkdir(parents=True)
                (base / f"{mode}_{tfm}.trx").write_text('<TestRun><ResultSummary outcome="Passed"><Counters total="1" executed="1" passed="1" failed="0"/></ResultSummary></TestRun>')
                package = "AutoMapSharp" if packages else "OtherPackage"
                (base / "trx" / "coverage.cobertura.xml").write_text(
                    f'<coverage><packages><package name="{package}"><classes><class filename="src\\A.cs"><lines>'
                    + ''.join(f'<line number="{i}" hits="{1 if i <= hits else 0}"/>' for i in range(1, line_total + 1))
                    + '</lines></class></classes></package></packages></coverage>')

    def test_trx_namespace_and_skipped_fallback(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "x.trx"
            path.write_text('<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><ResultSummary outcome="Completed"><Counters total="4" executed="3" passed="3" failed="0"/></ResultSummary></TestRun>')
            result = SUMMARY.parse_trx(path)
            self.assertEqual(result["skipped"], 1)
            self.assertEqual(result["failed_total"], 0)

    def test_cobertura_deduplicates_lines_and_merges_branches(self):
        with tempfile.TemporaryDirectory() as tmp:
            files = []
            xml = '<coverage><packages><package name="AutoMapSharp"><classes><class filename="src\\A.cs"><lines><line number="1" hits="1"/><line number="2" hits="0" branch=" True " condition-coverage="50% (1/2)"><conditions><condition number="0" type="jump" coverage="100%"/><condition number="0" type="jump" coverage="0%"/><condition number="1" type="jump" coverage="0%"/></conditions></line></lines></class><class filename="src/A.cs"><lines><line number="1" hits="0"/></lines></class></classes></package></packages></coverage>'
            for i in range(2):
                path = Path(tmp) / f"{i}.xml"
                path.write_text(xml)
                files.append(path)
            stats = SUMMARY.parse_reports(files)
            self.assertEqual(stats["AutoMapSharp"]["lines"], 2)
            self.assertEqual(stats["AutoMapSharp"]["covered"], 1)
            self.assertEqual(stats["AutoMapSharp"]["branch_covered"], 1)
            self.assertEqual(stats["AutoMapSharp"]["branches"], 2)

    def test_partial_summary_contains_missing_diagnostics(self):
        with tempfile.TemporaryDirectory() as tmp:
            summary, ok = SUMMARY.build_summary(tmp, "local", 90.0)
            self.assertFalse(ok)
            self.assertIn("MISSING", summary)
            self.assertIn("Diagnostics", summary)

    def test_threshold_boundary_and_valid_six_run_summary(self):
        with tempfile.TemporaryDirectory() as tmp:
            self.make_complete_results(tmp, 9)
            summary, passed = SUMMARY.build_summary(tmp, "local", 90.0)
            self.assertTrue(passed)
            self.assertIn("90.00%", summary)
        with tempfile.TemporaryDirectory() as tmp:
            self.make_complete_results(tmp, 8999, line_total=10000)
            _, passed = SUMMARY.build_summary(tmp, "local", 90.0)
            self.assertFalse(passed)

    def test_malformed_and_failed_trx_statuses(self):
        with tempfile.TemporaryDirectory() as tmp:
            self.make_complete_results(tmp, 10)
            broken = Path(tmp) / "default" / "net8.0" / "default_net8.0.trx"
            broken.write_text("<not-closed")
            failed = Path(tmp) / "interpreter" / "net8.0" / "interpreter_net8.0.trx"
            failed.write_text('<TestRun><ResultSummary outcome="Failed"><Counters total="4" executed="3" passed="2" failed="1" notExecuted="1"/></ResultSummary></TestRun>')
            summary, ok = SUMMARY.build_summary(tmp, "local", 90.0)
            self.assertFalse(ok)
            self.assertIn("PARSE_ERROR", summary)
            self.assertIn("Failed TRX", summary)
            self.assertIn("| interpreter | net8.0 | FAIL | 4 | 2 | 1 | 1 |", summary)

    def test_missing_or_zero_line_core_is_reported_with_other_packages(self):
        with tempfile.TemporaryDirectory() as tmp:
            self.make_complete_results(tmp, 2, line_total=2, packages=False)
            summary, ok = SUMMARY.build_summary(tmp, "local", 90.0)
            self.assertFalse(ok)
            self.assertIn("OtherPackage", summary)
            self.assertIn("package missing or has zero lines", summary)
        with tempfile.TemporaryDirectory() as tmp:
            self.make_complete_results(tmp, 2, line_total=2, packages=False)
            for mode in SUMMARY.MODES:
                for tfm in SUMMARY.TFMS:
                    path = next((Path(tmp) / mode / tfm).glob("*/coverage.cobertura.xml"))
                    path.write_text('<coverage><packages><package name="AutoMapSharp"><classes><class filename="core.cs"><lines/></class></classes></package><package name="OtherPackage"><classes><class filename="other.cs"><lines><line number="1" hits="1"/></lines></class></classes></package></packages></coverage>')
            summary, ok = SUMMARY.build_summary(tmp, "local", 90.0)
            self.assertFalse(ok)
            self.assertIn("OtherPackage", summary)
            self.assertIn("package missing or has zero lines", summary)

    def test_malformed_cobertura_keeps_other_valid_reports(self):
        with tempfile.TemporaryDirectory() as tmp:
            self.make_complete_results(tmp, 10)
            malformed = next((Path(tmp) / "default" / "net8.0").glob("*/coverage.cobertura.xml"))
            malformed.write_text("<coverage>")
            summary, ok = SUMMARY.build_summary(tmp, "local", 90.0)
            self.assertFalse(ok)
            self.assertIn("Malformed Cobertura", summary)
            self.assertIn("| AutoMapSharp |", summary)

    def test_main_appends_partial_summary_before_failure(self):
        with tempfile.TemporaryDirectory() as tmp:
            summary_path = Path(tmp) / "step-summary.md"
            summary_path.write_text("prior\n")
            old_argv = SUMMARY.sys.argv
            old_env = SUMMARY.os.environ.get("GITHUB_STEP_SUMMARY")
            try:
                SUMMARY.sys.argv = [str(SCRIPT), "--results-dir", tmp, "--os", "local"]
                SUMMARY.os.environ["GITHUB_STEP_SUMMARY"] = str(summary_path)
                self.assertEqual(SUMMARY.main(), 1)
            finally:
                SUMMARY.sys.argv = old_argv
                if old_env is None:
                    SUMMARY.os.environ.pop("GITHUB_STEP_SUMMARY", None)
                else:
                    SUMMARY.os.environ["GITHUB_STEP_SUMMARY"] = old_env
            contents = summary_path.read_text()
            self.assertTrue(contents.startswith("prior\n"))
            self.assertIn("Test and Coverage Summary", contents)
            self.assertIn("Diagnostics", contents)
            _, passed = SUMMARY.build_summary(tmp, "local", 90.0)
            self.assertFalse(passed)

    def test_branch_total_conflict_is_rejected(self):
        with tempfile.TemporaryDirectory() as tmp:
            paths = []
            for i, total in enumerate((2, 3)):
                path = Path(tmp) / f"{i}.xml"
                path.write_text(f'<coverage><packages><package name="AutoMapSharp"><classes><class filename="A.cs"><lines><line number="1" hits="1" branch="true" condition-coverage="50% (1/{total})"><conditions><condition number="0" type="jump" coverage="100%"/></conditions></line></lines></class></classes></package></packages></coverage>')
                paths.append(path)
            with self.assertRaisesRegex(ValueError, "branch total conflicts"):
                SUMMARY.parse_reports(paths)


if __name__ == "__main__":
    unittest.main()
