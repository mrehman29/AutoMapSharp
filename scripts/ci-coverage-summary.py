#!/usr/bin/env python3
"""Validate CI test and Cobertura artifacts, then publish a deterministic summary."""
import argparse
import glob
import os
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

MODES = ("default", "interpreter", "no-generated")
TFMS = ("net8.0", "net9.0")
NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"


def _find(node, path):
    result = node.find(path)
    if result is None:
        result = node.find(path.replace(NS, ""))
    return result


def parse_trx(path):
    root = ET.parse(path).getroot()
    summary = _find(root, f"{NS}ResultSummary")
    if summary is None:
        raise ValueError("missing ResultSummary")
    counters = _find(summary, f"{NS}Counters")
    if counters is None:
        raise ValueError("missing Counters")
    values = {}
    for name in ("total", "executed", "passed", "failed", "error", "timeout", "aborted", "inconclusive", "notExecuted"):
        raw = counters.get(name)
        try:
            values[name] = int(raw) if raw is not None else 0
        except ValueError as exc:
            raise ValueError(f"invalid counter {name}: {raw}") from exc
    values["outcome"] = summary.get("outcome", "")
    values["skipped"] = values["notExecuted"] if "notExecuted" in counters.attrib else max(0, values["total"] - values["executed"])
    values["failed_total"] = sum(values[k] for k in ("failed", "error", "timeout", "aborted"))
    return values


def parse_reports(paths):
    lines, branches = {}, {}
    packages = set()
    for path in paths:
        root = ET.parse(path).getroot()
        if root.tag != "coverage" or root.find("packages") is None:
            raise ValueError(f"{path}: expected coverage root and packages")
        for package in root.find("packages").findall("package"):
            pname = package.get("name")
            if pname is None:
                raise ValueError(f"{path}: package missing name")
            packages.add(pname)
            for cls in package.findall(".//class"):
                filename = (cls.get("filename") or "").replace("\\", "/")
                for line in cls.findall("./lines/line"):
                    try:
                        number, hits = int(line.get("number")), int(line.get("hits"))
                    except (TypeError, ValueError) as exc:
                        raise ValueError(f"{path}: line missing integer number/hits") from exc
                    key = pname, filename, number
                    lines[key] = max(lines.get(key, 0), hits)
                    if (line.get("branch") or "").strip().lower() == "true":
                        condition = line.get("condition-coverage", "")
                        match = re.fullmatch(r"\s*([\d.]+)%\s*\((\d+)\s*/\s*(\d+)\)\s*", condition)
                        if not match:
                            raise ValueError(f"{path}: invalid condition-coverage {condition!r}")
                        covered, total = int(match.group(2)), int(match.group(3))
                        if key in branches and branches[key][0] != total:
                            raise ValueError(f"{path}: branch total conflicts for {key}")
                        branches[key] = (total, min(total, max(covered, branches.get(key, (total, 0))[1])))
    stats = {}
    for pname in sorted(packages):
        package_lines = [hits for (name, _, _), hits in lines.items() if name == pname]
        package_branches = [v for (name, _, _), v in branches.items() if name == pname]
        total, covered = len(package_lines), sum(1 for h in package_lines if h > 0)
        bt, bc = sum(v[0] for v in package_branches), sum(v[1] for v in package_branches)
        stats[pname] = {"lines": total, "covered": covered, "line_pct": 100 * covered / total if total else 0.0,
                        "branches": bt, "branch_covered": bc, "branch_pct": 100 * bc / bt if bt else 0.0}
    return stats


def build_summary(results_dir, os_name, threshold):
    diagnostics, rows = [], []
    reports = []
    ok = True
    for mode in MODES:
        for tfm in TFMS:
            base = Path(results_dir) / mode / tfm
            trx = base / f"{mode}_{tfm}.trx"
            if not trx.is_file():
                diagnostics.append(f"Missing TRX: {trx}")
                rows.append((mode, tfm, "MISSING", "—", "—", "—", "—"))
                ok = False
            else:
                try:
                    data = parse_trx(trx)
                    result = "PASS" if data["outcome"] in ("Completed", "Passed") and data["failed_total"] == 0 else "FAIL"
                    if result == "FAIL":
                        diagnostics.append(f"Failed TRX: {trx} (outcome={data['outcome']}, failures={data['failed_total']})")
                        ok = False
                    rows.append((mode, tfm, result, data["total"], data["passed"], data["skipped"], data["failed_total"]))
                except (ET.ParseError, ValueError) as exc:
                    diagnostics.append(f"Malformed TRX: {trx}: {exc}")
                    rows.append((mode, tfm, "PARSE_ERROR", "—", "—", "—", "—"))
                    ok = False
            found = sorted(glob.glob(str(base / "*" / "coverage.cobertura.xml")))
            if len(found) != 1:
                diagnostics.append(f"Expected exactly one Cobertura file under {base}; found {len(found)}")
                ok = False
            else:
                reports.append(found[0])
    packages = {}
    valid_reports = []
    for report in reports:
        try:
            parse_reports([report])  # Validate independently so other reports remain usable.
            valid_reports.append(report)
        except (ET.ParseError, ValueError) as exc:
            diagnostics.append(f"Malformed Cobertura: {report}: {exc}")
            ok = False
    if valid_reports:
        try:
            packages = parse_reports(valid_reports)
        except (ET.ParseError, ValueError) as exc:
            diagnostics.append(f"Cobertura merge error: {exc}")
            packages, ok = {}, False
    core = packages.get("AutoMapSharp")
    if not core or core["lines"] == 0:
        diagnostics.append("AutoMapSharp package missing or has zero lines")
        ok = False
    elif core["line_pct"] < threshold:
        diagnostics.append(f"AutoMapSharp line coverage {core['line_pct']:.2f}% is below {threshold:.2f}%")
        ok = False
    out = [f"## Test and Coverage Summary — {os_name}", "", "### Test Results", "", "| Mode | TFM | Status | Total | Passed | Skipped | Failed |", "|---|---|---:|---:|---:|---:|---:|"]
    out.extend("| " + " | ".join(map(str, row)) + " |" for row in rows)
    out += ["", "### Code Coverage", "", "| Package | Role | Lines | Line coverage | Branches | Branch coverage | Gate |", "|---|---|---:|---:|---:|---:|---|"]
    for name, s in sorted(packages.items()):
        gate = ("PASS" if core and core["line_pct"] >= threshold else "FAIL") if name == "AutoMapSharp" else "—"
        out.append(f"| {name} | {'Core Engine' if name == 'AutoMapSharp' else '—'} | {s['covered']}/{s['lines']} | {s['line_pct']:.2f}% | {s['branch_covered']}/{s['branches']} | {s['branch_pct']:.2f}% | {gate} |")
    out += ["", "### Diagnostics", ""]
    out.extend(f"- {d}" for d in diagnostics) if diagnostics else out.append("- None")
    out.append("")
    return "\n".join(out), ok


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--results-dir", required=True)
    parser.add_argument("--os", required=True)
    parser.add_argument("--min-core-coverage", type=float, default=90.0)
    args = parser.parse_args()
    summary, ok = build_summary(args.results_dir, args.os, args.min_core_coverage)
    target = os.environ.get("GITHUB_STEP_SUMMARY")
    if target:
        with open(target, "a", encoding="utf-8") as stream:
            stream.write(summary)
    print(summary, end="")
    if not ok:
        print("::error::Test or coverage validation failed", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
