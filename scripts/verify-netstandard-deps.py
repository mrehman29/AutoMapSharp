#!/usr/bin/env python3
"""Verify that netstandard2.0 package metadata and restore graphs contain no modern-only leaks."""

from __future__ import annotations

import argparse
import json
import sys
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

NUSPEC_ALLOWLISTS: dict[str, set[str]] = {
    "AutoMapSharp": set(),
    "AutoMapSharp.Collections": {"AutoMapSharp"},
    "AutoMapSharp.Extensions.DependencyInjection": {
        "AutoMapSharp",
        "Microsoft.Extensions.DependencyInjection.Abstractions",
    },
}

ASSETS_ALLOWLISTS: dict[str, set[str]] = {
    "AutoMapSharp": {
        "NETStandard.Library",
        "Microsoft.NETCore.Platforms",
        "Microsoft.CodeAnalysis.PublicApiAnalyzers",
    },
    "AutoMapSharp.Collections": {
        "AutoMapSharp",
        "NETStandard.Library",
        "Microsoft.NETCore.Platforms",
        "Microsoft.CodeAnalysis.PublicApiAnalyzers",
    },
    "AutoMapSharp.Extensions.DependencyInjection": {
        "AutoMapSharp",
        "NETStandard.Library",
        "Microsoft.NETCore.Platforms",
        "Microsoft.CodeAnalysis.PublicApiAnalyzers",
        "Microsoft.Extensions.DependencyInjection.Abstractions",
        "Microsoft.Bcl.AsyncInterfaces",
        "System.Threading.Tasks.Extensions",
        "System.Runtime.CompilerServices.Unsafe",
    },
}

NETSTANDARD_NUSPEC_TFM = ".NETStandard2.0"
# project.assets.json has keyed the netstandard2.0 target graph both as the framework name
# (".NETStandard,Version=v2.0") and as the TFM alias ("netstandard2.0"), depending on the SDK.
NETSTANDARD_ASSETS_KEYS = (".NETStandard,Version=v2.0", "netstandard2.0")


def read_version_from_props(props_path: Path) -> str:
    """Read <Version> from Directory.Build.props, failing if missing or empty."""
    if not props_path.is_file():
        raise ValueError(f"Missing Directory.Build.props at {props_path}")

    root = ET.fromstring(props_path.read_text(encoding="utf-8"))
    for elem in root.iter():
        if "}" in elem.tag:
            elem.tag = elem.tag.split("}", 1)[1]

    version_elem = root.find(".//Version")
    if version_elem is None or not (version_elem.text or "").strip():
        raise ValueError(f"Missing <Version> element in {props_path}")
    return version_elem.text.strip()


def strip_xml_namespaces(root: ET.Element) -> None:
    """Strip XML namespaces in-place so nuspec schemas parse uniformly."""
    for elem in root.iter():
        if "}" in elem.tag:
            elem.tag = elem.tag.split("}", 1)[1]


def verify_nupkg_nuspec(nupkg_path: Path, package_id: str, allowed_deps: set[str]) -> list[str]:
    """Verify the .NETStandard2.0 dependency group inside a packed .nupkg."""
    if not nupkg_path.is_file():
        return [f"Missing expected package: {nupkg_path}"]

    try:
        with zipfile.ZipFile(nupkg_path, "r") as zf:
            nuspecs = [name for name in zf.namelist() if name.endswith(".nuspec")]
            if not nuspecs:
                return [f"{nupkg_path.name}: missing .nuspec inside package"]
            nuspec_bytes = zf.read(nuspecs[0])
    except zipfile.BadZipFile as exc:
        return [f"{nupkg_path.name}: invalid zip archive ({exc})"]

    try:
        root = ET.fromstring(nuspec_bytes)
    except ET.ParseError as exc:
        return [f"{nupkg_path.name}: malformed .nuspec XML ({exc})"]

    strip_xml_namespaces(root)

    groups = root.findall("./metadata/dependencies/group")
    netstandard_groups = [
        group for group in groups if group.attrib.get("targetFramework") == NETSTANDARD_NUSPEC_TFM
    ]
    if not netstandard_groups:
        return [f"{nupkg_path.name}: missing <group targetFramework=\"{NETSTANDARD_NUSPEC_TFM}\"> in .nuspec"]

    dep_ids = {
        dep.attrib["id"]
        for group in netstandard_groups
        for dep in group.findall("dependency")
        if "id" in dep.attrib
    }

    unexpected = sorted(dep_ids - allowed_deps)
    if unexpected:
        return [
            f"{package_id}: unexpected {NETSTANDARD_NUSPEC_TFM} .nuspec dependencies: {', '.join(unexpected)}"
        ]
    return []


def _netstandard_target_candidates(project: object) -> set[str]:
    """Return the lower-cased `targets` keys that may hold the netstandard2.0 graph."""
    fixed = {key.lower() for key in NETSTANDARD_ASSETS_KEYS}
    candidates = set(fixed)
    frameworks = project.get("frameworks") if isinstance(project, dict) else None
    if not isinstance(frameworks, dict):
        return candidates

    for fw_key, entry in frameworks.items():
        alias = entry.get("targetAlias") if isinstance(entry, dict) else None
        framework = entry.get("framework") if isinstance(entry, dict) else None
        names = [fw_key, alias, framework]
        if any(isinstance(name, str) and name.lower() in fixed for name in names):
            for name in (fw_key, alias):
                if isinstance(name, str) and name:
                    candidates.add(name.lower())
    return candidates


def verify_project_assets(assets_path: Path, project_name: str, allowed_pkgs: set[str]) -> list[str]:
    """Verify every netstandard2.0 target graph in project.assets.json.

    The graph is found whatever the key format: the framework name (".NETStandard,Version=v2.0"),
    the TFM alias ("netstandard2.0"), or a custom alias that `project.frameworks` maps to
    netstandard2.0. Keys are matched exactly, case-insensitively, so netstandard2.1 and
    RID-qualified graphs such as "netstandard2.0/win-x64" never match.
    """
    if not assets_path.is_file():
        return [f"Missing project.assets.json for {project_name}: {assets_path}"]

    try:
        data = json.loads(assets_path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        return [f"{project_name}: failed to parse {assets_path} ({exc})"]

    if not isinstance(data, dict):
        return [f"{project_name}: unexpected JSON root ({type(data).__name__}) in {assets_path}"]

    targets = data.get("targets")
    if not isinstance(targets, dict):
        return [f"{project_name}: missing or invalid 'targets' object in {assets_path}"]

    project = data.get("project")
    candidates = _netstandard_target_candidates(project)
    matched_keys = [key for key in targets if key.lower() in candidates]
    if not matched_keys:
        frameworks = project.get("frameworks") if isinstance(project, dict) else None
        declared = sorted(frameworks.keys()) if isinstance(frameworks, dict) else []
        return [
            f"{project_name}: no netstandard2.0 target in {assets_path} "
            f"(targets keys: {sorted(targets.keys())}; version: {data.get('version')!r}; "
            f"project.frameworks: {declared})"
        ]

    errors: list[str] = []
    for key in matched_keys:
        target_graph = targets[key]
        if not isinstance(target_graph, dict):
            errors.append(f"{project_name}: invalid target graph for '{key}' in {assets_path}")
            continue

        resolved_ids = {name.split("/", 1)[0] for name in target_graph.keys()}
        unexpected = sorted(resolved_ids - allowed_pkgs)
        if unexpected:
            errors.append(
                f"{project_name}: unexpected '{key}' packages in project.assets.json: {', '.join(unexpected)}"
            )
    return errors


def run_verification(repo_root: Path, packages_dir: Path, version: str) -> list[str]:
    """Run both .nuspec and project.assets.json netstandard2.0 dependency checks."""
    errors: list[str] = []

    for package_id, allowed_deps in NUSPEC_ALLOWLISTS.items():
        nupkg_path = packages_dir / f"{package_id}.{version}.nupkg"
        errors.extend(verify_nupkg_nuspec(nupkg_path, package_id, allowed_deps))

    for project_name, allowed_pkgs in ASSETS_ALLOWLISTS.items():
        assets_path = repo_root / "src" / project_name / "obj" / "project.assets.json"
        errors.extend(verify_project_assets(assets_path, project_name, allowed_pkgs))

    return errors


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Verify netstandard2.0 dependency closure for AutoMapSharp runtime packages."
    )
    parser.add_argument(
        "packages_dir",
        nargs="?",
        default=None,
        help="Directory containing packed .nupkg files (default: <repo>/artifacts/packages).",
    )
    parser.add_argument(
        "version",
        nargs="?",
        default=None,
        help="Package version (default: <Version> from Directory.Build.props).",
    )
    args = parser.parse_args(argv)

    repo_root = Path(__file__).resolve().parents[1]
    packages_dir = Path(args.packages_dir) if args.packages_dir else repo_root / "artifacts" / "packages"

    try:
        version = args.version if args.version else read_version_from_props(repo_root / "Directory.Build.props")
    except ValueError as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 1

    errors = run_verification(repo_root, packages_dir, version)
    if errors:
        for err in errors:
            print(f"ERROR: {err}", file=sys.stderr)
        return 1

    print(
        f"Verified netstandard2.0 dependency closure for {len(NUSPEC_ALLOWLISTS)} runtime packages "
        f"(version {version}) in {packages_dir}."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
