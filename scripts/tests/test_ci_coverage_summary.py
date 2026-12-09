import importlib.util
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).parents[1] / "ci-coverage-summary.py"
SPEC = importlib.util.spec_from_file_location("coverage_summary", SCRIPT)
SUMMARY = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(SUMMARY)


class CoverageSummaryTests(unittest.TestCase):
    def make_complete_results(self, root, hits):
        for mode in SUMMARY.MODES:
            for tfm in SUMMARY.TFMS:
                base = Path(root) / mode / tfm
                (base / "trx").mkdir(parents=True)
                (base / f"{mode}_{tfm}.trx").write_text('<TestRun><ResultSummary outcome="Passed"><Counters total="1" executed="1" passed="1" failed="0"/></ResultSummary></TestRun>')
                (base / "trx" / "coverage.cobertura.xml").write_text(
                    '<coverage><packages><package name="AutoMapSharp"><classes><class filename="src\\A.cs"><lines>'
                    + ''.join(f'<line number="{i}" hits="{1 if i <= hits else 0}"/>' for i in range(1, 11))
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
            xml = '<coverage><packages><package name="AutoMapSharp"><classes><class filename="src\\A.cs"><lines><line number="1" hits="1"/><line number="2" hits="0" branch="true" condition-coverage="50% (1/2)"/></lines></class><class filename="src/A.cs"><lines><line number="1" hits="0"/></lines></class></classes></package></packages></coverage>'
            for i in range(2):
                path = Path(tmp) / f"{i}.xml"
                path.write_text(xml)
                files.append(path)
            stats = SUMMARY.parse_reports(files, [])
            self.assertEqual(stats["AutoMapSharp"]["lines"], 2)
            self.assertEqual(stats["AutoMapSharp"]["covered"], 1)
            self.assertEqual(stats["AutoMapSharp"]["branch_covered"], 1)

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
            self.make_complete_results(tmp, 8)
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
                SUMMARY.parse_reports(paths, [])


if __name__ == "__main__":
    unittest.main()
