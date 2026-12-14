from __future__ import annotations

import importlib.util
import json
import tempfile
import unittest
import zipfile
from pathlib import Path

SCRIPT = Path(__file__).parents[1] / "verify-netstandard-deps.py"
SPEC = importlib.util.spec_from_file_location("verify_netstandard_deps", SCRIPT)
VERIFIER = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(VERIFIER)


def write_nupkg(path: Path, package_id: str, netstandard_deps: list[str] | None, *, ns: str = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd") -> None:
    if netstandard_deps is None:
        groups_xml = '<group targetFramework="net8.0" />'
    else:
        deps_xml = "".join(f'<dependency id="{dep}" version="1.0.0" />' for dep in netstandard_deps)
        groups_xml = f'<group targetFramework=".NETStandard2.0">{deps_xml}</group>'

    nuspec = (
        f'<?xml version="1.0" encoding="utf-8"?>'
        f'<package xmlns="{ns}">'
        f"<metadata><id>{package_id}</id><version>1.0.0</version>"
        f"<dependencies>{groups_xml}</dependencies>"
        f"</metadata></package>"
    )
    path.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(path, "w") as zf:
        zf.writestr(f"{package_id}.nuspec", nuspec)


LEGACY_KEY = ".NETStandard,Version=v2.0"
ALIAS_KEY = "netstandard2.0"
# project.frameworks as a v3 assets file writes it: keyed by alias while targets use the framework name.
V3_FRAMEWORKS = {"netstandard2.0": {"targetAlias": "netstandard2.0"}}


def assets_path_for(repo_root: Path, project_name: str) -> Path:
    return repo_root / "src" / project_name / "obj" / "project.assets.json"


def graph(pkgs: list[str]) -> dict:
    return {f"{pkg}/1.0.0": {} for pkg in pkgs}


def write_raw_assets(repo_root: Path, project_name: str, data: object) -> Path:
    path = assets_path_for(repo_root, project_name)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data), encoding="utf-8")
    return path


def write_assets(
    repo_root: Path,
    project_name: str,
    pkgs: list[str] | None,
    *,
    target_key: str = LEGACY_KEY,
    frameworks: dict | None = None,
) -> Path:
    targets = {} if pkgs is None else {target_key: graph(pkgs)}
    data: dict = {"version": 3, "targets": targets}
    if frameworks is not None:
        data["project"] = {"frameworks": frameworks}
    return write_raw_assets(repo_root, project_name, data)


class VerifyNetStandardDepsTests(unittest.TestCase):
    def make_valid_layout(self, root: Path, version: str = "1.0.0") -> Path:
        packages_dir = root / "artifacts" / "packages"
        write_nupkg(packages_dir / f"AutoMapSharp.{version}.nupkg", "AutoMapSharp", [])
        write_nupkg(packages_dir / f"AutoMapSharp.Collections.{version}.nupkg", "AutoMapSharp.Collections", ["AutoMapSharp"])
        write_nupkg(
            packages_dir / f"AutoMapSharp.Extensions.DependencyInjection.{version}.nupkg",
            "AutoMapSharp.Extensions.DependencyInjection",
            ["AutoMapSharp", "Microsoft.Extensions.DependencyInjection.Abstractions"],
        )
        # Non-runtime packages should be ignored by the verifier.
        write_nupkg(packages_dir / f"AutoMapSharp.MigrationAnalyzer.{version}.nupkg", "AutoMapSharp.MigrationAnalyzer", ["Microsoft.CodeAnalysis.CSharp"])

        for project_name, allowlist in VERIFIER.ASSETS_ALLOWLISTS.items():
            write_assets(root, project_name, sorted(allowlist))
        return packages_dir

    def test_valid_layout_passes(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            packages_dir = self.make_valid_layout(root)
            errors = VERIFIER.run_verification(root, packages_dir, "1.0.0")
            self.assertEqual(errors, [])

    def test_nuspec_leak_in_core_fails(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            packages_dir = self.make_valid_layout(root)
            write_nupkg(
                packages_dir / "AutoMapSharp.1.0.0.nupkg",
                "AutoMapSharp",
                ["Microsoft.Extensions.DependencyInjection.Abstractions"],
                ns="http://schemas.microsoft.com/packaging/2012/06/nuspec.xsd",
            )
            errors = VERIFIER.run_verification(root, packages_dir, "1.0.0")
            self.assertTrue(any("AutoMapSharp" in err and "Microsoft.Extensions.DependencyInjection.Abstractions" in err for err in errors))

    def test_missing_netstandard_group_fails_closed(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            packages_dir = self.make_valid_layout(root)
            write_nupkg(packages_dir / "AutoMapSharp.Collections.1.0.0.nupkg", "AutoMapSharp.Collections", None)
            errors = VERIFIER.run_verification(root, packages_dir, "1.0.0")
            self.assertTrue(any("missing <group targetFramework=\".NETStandard2.0\">" in err for err in errors))

    def test_assets_leak_in_collections_fails(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            packages_dir = self.make_valid_layout(root)
            leaked = sorted(VERIFIER.ASSETS_ALLOWLISTS["AutoMapSharp.Collections"] | {"System.Text.Json"})
            write_assets(root, "AutoMapSharp.Collections", leaked)
            errors = VERIFIER.run_verification(root, packages_dir, "1.0.0")
            self.assertTrue(any("AutoMapSharp.Collections" in err and "System.Text.Json" in err for err in errors))

    def test_missing_assets_file_fails_closed(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            packages_dir = self.make_valid_layout(root)
            (root / "src" / "AutoMapSharp" / "obj" / "project.assets.json").unlink()
            errors = VERIFIER.run_verification(root, packages_dir, "1.0.0")
            self.assertTrue(any("Missing project.assets.json for AutoMapSharp" in err for err in errors))


    # --- Amendment r2: key-format-agnostic netstandard2.0 target resolution ---

    def verify_core(self, root: Path) -> list[str]:
        return VERIFIER.verify_project_assets(
            assets_path_for(root, "AutoMapSharp"), "AutoMapSharp", VERIFIER.ASSETS_ALLOWLISTS["AutoMapSharp"]
        )

    def test_valid_layout_passes_with_legacy_and_alias_keys(self):
        for key in (LEGACY_KEY, ALIAS_KEY):
            with self.subTest(target_key=key), tempfile.TemporaryDirectory() as tmp:
                root = Path(tmp)
                packages_dir = self.make_valid_layout(root)
                for project_name, allowlist in VERIFIER.ASSETS_ALLOWLISTS.items():
                    write_assets(root, project_name, sorted(allowlist), target_key=key, frameworks=V3_FRAMEWORKS)
                self.assertEqual(VERIFIER.run_verification(root, packages_dir, "1.0.0"), [])

    def test_leak_under_alias_key_fails(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            leaked = sorted(VERIFIER.ASSETS_ALLOWLISTS["AutoMapSharp"] | {"System.Text.Json"})
            write_assets(root, "AutoMapSharp", leaked, target_key=ALIAS_KEY, frameworks=V3_FRAMEWORKS)
            errors = self.verify_core(root)
            self.assertEqual(len(errors), 1)
            self.assertIn("'netstandard2.0'", errors[0])
            self.assertIn("System.Text.Json", errors[0])

    def test_custom_alias_resolved_through_project_frameworks(self):
        frameworks = {"ns20": {"targetAlias": "ns20", "framework": "netstandard2.0"}}
        clean = sorted(VERIFIER.ASSETS_ALLOWLISTS["AutoMapSharp"])
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            write_assets(root, "AutoMapSharp", clean, target_key="ns20", frameworks=frameworks)
            self.assertEqual(self.verify_core(root), [])

            write_assets(root, "AutoMapSharp", clean + ["System.Text.Json"], target_key="ns20", frameworks=frameworks)
            errors = self.verify_core(root)
            self.assertEqual(len(errors), 1)
            self.assertIn("'ns20'", errors[0])
            self.assertIn("System.Text.Json", errors[0])

    def test_every_matching_key_is_verified(self):
        clean = sorted(VERIFIER.ASSETS_ALLOWLISTS["AutoMapSharp"])
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            write_raw_assets(root, "AutoMapSharp", {
                "version": 3,
                "targets": {LEGACY_KEY: graph(clean), ALIAS_KEY: graph(clean + ["System.Text.Json"])},
                "project": {"frameworks": V3_FRAMEWORKS},
            })
            errors = self.verify_core(root)
            self.assertEqual(len(errors), 1)
            self.assertIn("'netstandard2.0'", errors[0])
            self.assertIn("System.Text.Json", errors[0])

    def test_declared_netstandard_without_target_fails_with_diagnostics(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            write_raw_assets(root, "AutoMapSharp", {
                "version": 4,
                "targets": {"net8.0": {}, "net9.0": {}},
                "project": {"frameworks": {"net8.0": {}, "net9.0": {}, "netstandard2.0": {}}},
            })
            errors = self.verify_core(root)
            self.assertEqual(len(errors), 1)
            self.assertIn("no netstandard2.0 target", errors[0])
            self.assertIn("'net8.0'", errors[0])
            self.assertIn("'net9.0'", errors[0])
            self.assertIn("version: 4", errors[0])
            self.assertIn("project.frameworks: ['net8.0', 'net9.0', 'netstandard2.0']", errors[0])

    def test_non_matching_keys_do_not_resolve(self):
        clean = sorted(VERIFIER.ASSETS_ALLOWLISTS["AutoMapSharp"])
        for key in ("netstandard2.1", ".NETStandard,Version=v2.1", "netstandard2.0/win-x64"):
            with self.subTest(target_key=key), tempfile.TemporaryDirectory() as tmp:
                root = Path(tmp)
                write_assets(root, "AutoMapSharp", clean, target_key=key, frameworks=V3_FRAMEWORKS)
                errors = self.verify_core(root)
                self.assertEqual(len(errors), 1)
                self.assertIn("no netstandard2.0 target", errors[0])

    def test_malformed_assets_return_clean_errors(self):
        cases = {
            "targets is a list": {"version": 3, "targets": []},
            "targets is a string": {"version": 3, "targets": "netstandard2.0"},
            "root is a list": [{"targets": {}}],
        }
        for label, data in cases.items():
            with self.subTest(label), tempfile.TemporaryDirectory() as tmp:
                root = Path(tmp)
                write_raw_assets(root, "AutoMapSharp", data)
                errors = self.verify_core(root)
                self.assertEqual(len(errors), 1)
                self.assertIn("AutoMapSharp", errors[0])

    def test_empty_targets_reports_no_netstandard_target(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            write_assets(root, "AutoMapSharp", None)
            errors = self.verify_core(root)
            self.assertEqual(len(errors), 1)
            self.assertIn("no netstandard2.0 target", errors[0])
            self.assertIn("targets keys: []", errors[0])

    def test_key_matching_is_case_insensitive(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            write_assets(root, "AutoMapSharp", sorted(VERIFIER.ASSETS_ALLOWLISTS["AutoMapSharp"]),
                         target_key="NetStandard2.0", frameworks={"NETSTANDARD2.0": {"targetAlias": "NETSTANDARD2.0"}})
            self.assertEqual(self.verify_core(root), [])

if __name__ == "__main__":
    unittest.main()
