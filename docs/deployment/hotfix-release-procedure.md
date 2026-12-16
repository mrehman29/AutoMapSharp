# Hotfix Release Procedure (`1.0.x`)

This page explains how patch releases of the 1.0 line (`1.0.1`, `1.0.2`, ...) are prepared and published from the `1.0.x` maintenance branch. For the general release mechanics (API key, the **Publish to NuGet** workflow, what gets published), see [Publishing to NuGet](publishing-to-nuget.md).

## 1. One-time `1.0.x` branch setup (maintainer)

Do this once, after `v1.0.0` has been tagged and published to nuget.org:

```bash
git fetch origin --tags
git checkout -b 1.0.x v1.0.0
git push -u origin 1.0.x
```

Then, in **Settings > Branches** on GitHub, add a branch protection rule for `1.0.x`:

- Require a pull request before merging.
- Require the `Build & Test` status checks from `.github/workflows/ci.yml` to pass. CI runs on pushes to and pull requests into both `main` and `1.0.x`.
- Do not allow force pushes or deletions.

> **Note:** On a freshly cut `1.0.x` branch, `Directory.Build.props` still has `<Version>1.0.0</Version>`, so package baseline validation against `1.0.0` is inactive. It turns on automatically with the first release PR that bumps `<Version>` to `1.0.1`. To run it earlier, pass `-p:PackageValidationBaselineVersion=1.0.0` to `dotnet pack`.

## 2. Hotfix workflow (fix and backport)

1. Fix the bug on `main` first, through a normal pull request.
2. Create a hotfix branch from `1.0.x`, named `fix/<issue>_<short_description>`, and cherry-pick the fix commit(s) onto it:

   ```bash
   git fetch origin
   git checkout -b fix/123_null_member_crash origin/1.0.x
   git cherry-pick -x <commit-sha>
   git push -u origin fix/123_null_member_crash
   ```

3. Open a pull request into `1.0.x` that links the issue and the original `main` pull request.
4. **Never merge `main` into `1.0.x`.** Only individual, reviewed fixes are backported.
5. If a fix applies only to `1.0.x`, land it through a pull request into `1.0.x`, and forward-port it to `main` when it also applies there.

## 3. Compatibility and versioning rules on `1.0.x`

- Only patch releases are made from `1.0.x`. No new features, no breaking public API changes and no breaking behavior changes.
- The public API checks must pass with zero warnings or errors (warnings are errors in this repository):
  - `Microsoft.CodeAnalysis.PublicApiAnalyzers` compares the code with `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt` on every build.
  - **Package validation** (`EnablePackageValidation` in `AutoMapSharp`, `AutoMapSharp.Collections` and `AutoMapSharp.Extensions.DependencyInjection`) runs on `dotnet pack`. When `<Version>` is anything other than `1.0.0`, `Directory.Build.targets` sets `PackageValidationBaselineVersion` to `1.0.0`, so each package is compared with its published `1.0.0` package from nuget.org and any binary or source breaking change (`CP*` / `PKV*` diagnostics) fails the pack.
- Package validation downloads the `1.0.0` packages from nuget.org. For an offline pack, pass `-p:DisablePackageBaselineValidation=true`; CI and the release workflow always run with the baseline enabled.

## 4. Preparing a `1.0.x` release pull request

Open a pull request into `1.0.x` that:

1. Updates `<Version>` in `Directory.Build.props` (for example, to `1.0.1`).
2. Updates `<PackageReleaseNotes>` in `Directory.Build.props` to link the new tag (`.../blob/v1.0.1/CHANGELOG.md`).
3. Adds a `## 1.0.1` section to `CHANGELOG.md` that summarizes the fixes.
4. Moves any entries in `PublicAPI.Unshipped.txt` or `AnalyzerReleases.Unshipped.md` to the matching `*.Shipped.*` file under the new version.

Before requesting review, run the full local verification from the repository root:

```bash
dotnet restore AutoMapSharp.Core.slnf
dotnet build AutoMapSharp.Core.slnf -c Release --no-restore
dotnet test tests/AutoMapSharp.Tests/AutoMapSharp.Tests.csproj -c Release --no-build
AUTOMAPSHARP_PREFER_INTERPRETATION=1 dotnet test tests/AutoMapSharp.Tests/AutoMapSharp.Tests.csproj -c Release --no-build
AUTOMAPSHARP_DISABLE_GENERATED=1 dotnet test tests/AutoMapSharp.Tests/AutoMapSharp.Tests.csproj -c Release --no-build
./scripts/pack-and-test.sh     # includes package validation against the 1.0.0 baseline
./scripts/verify-packages.sh   # run on a clean, committed tree
```

## 5. Tagging and publishing

After the release pull request is merged into `1.0.x`:

```bash
git checkout 1.0.x
git pull origin 1.0.x
git tag v1.0.1
git push origin v1.0.1
```

The **Publish to NuGet** workflow (`.github/workflows/release.yml`) starts from the tag. It checks that the tag equals `v<Version>`, builds, runs the tests, packs and tests the packages (including package validation), and pushes all five packages to nuget.org, after approval if the `nuget` environment has required reviewers. It triggers on tags, not branches, so tags pushed from `1.0.x` need no workflow changes to trigger.

When the tag's commit has the updated workflow that generates SBOMs and build provenance attestations (it is on `main`, and on `1.0.x` only once that workflow change has been backported there), the workflow also attests the `.nupkg` and `.snupkg` files and attaches the five CycloneDX SBOM files (`*.cdx.json`) to the GitHub Release for `v1.0.1`. It creates the release with generated release notes if it does not exist yet, or uploads the SBOMs with `--clobber` if it does. Edit that release to add the notes from `CHANGELOG.md`.

If `1.0.x` still has the earlier workflow, no SBOMs or attestations are produced: create a GitHub Release for `v1.0.1` by hand with the notes from `CHANGELOG.md`.

In both cases, make sure the fixes are also recorded in the `CHANGELOG.md` on `main`.
