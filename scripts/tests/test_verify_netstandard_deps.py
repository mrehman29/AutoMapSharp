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


def write_assets(repo_root: Path, project_name: str, pkgs: list[str] | None) -> None:
    assets_path = repo_root / "src" / project_name / "obj" / "project.assets.json"
    assets_path.parent.mkdir(parents=True, exist_ok=True)
    targets = {} if pkgs is None else {".NETStandard,Version=v2.0": {f"{pkg}/1.0.0": {} for pkg in pkgs}}
    assets_path.write_text(json.dumps({"targets": targets}), encoding="utf-8")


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


if __name__ == "__main__":
    unittest.main()
