# Publishing to NuGet

This page explains how AutoMapSharp packages get from this repository to [nuget.org](https://www.nuget.org).

## What gets published

| Package | Project |
|---|---|
| `AutoMapSharp` | `src/AutoMapSharp` |
| `AutoMapSharp.Extensions.DependencyInjection` | `src/AutoMapSharp.Extensions.DependencyInjection` |
| `AutoMapSharp.Collections` | `src/AutoMapSharp.Collections` |
| `AutoMapSharp.MigrationAnalyzer` | `src/AutoMapSharp.MigrationAnalyzer` |
| `dotnet-automapsharp-migrate` | `src/AutoMapSharp.Cli` |

The source generator and the compile-time analyzers are not separate packages. They ship inside `AutoMapSharp`.

## Where the package information comes from

- **Shared details** are in `Directory.Build.props`: version, authors, license, project URL, icon, release notes and Source Link settings.
- **Package-specific details** are in each project file: the package ID, title, description and tags.
- **The nuget.org page** for each package shows the `README.md` next to its project file. These READMEs use absolute GitHub links, because relative links do not work on nuget.org.
- **The icon** is `assets/icon.png`.
- **Release notes** point to `CHANGELOG.md` and `MIGRATION_GUIDE.md`.

## One-time setup

1. Sign in to [nuget.org](https://www.nuget.org) and open **API Keys**.
2. Create a key with the **Push** scope. Use the glob pattern `AutoMapSharp*`, and add `dotnet-automapsharp-migrate` as a second pattern, or create a second key for it.
3. In the GitHub repository, open **Settings > Secrets and variables > Actions** and add a secret named `NUGET_API_KEY` with the key.
4. Optionally, open **Settings > Environments**, create an environment named `nuget` and add yourself as a required reviewer. Each release then waits for your approval before it pushes anything.

## Releasing a version

> Patch releases of the 1.0 line (`1.0.1`, `1.0.2`, ...) are made from the `1.0.x` maintenance branch. Follow the [Hotfix Release Procedure](hotfix-release-procedure.md) for those.

1. Update `<Version>` in `Directory.Build.props`.
2. Add a section for the version to `CHANGELOG.md`.
3. Merge to `main`.
4. Tag the commit and push the tag. The tag must be `v` followed by the exact version:

   ```bash
   git tag v1.0.0
   git push origin v1.0.0
   ```

The **Publish to NuGet** workflow (`.github/workflows/release.yml`) then runs two jobs:

1. **`build`** (read-only permissions) checks that the tag matches the version, builds, runs the tests, packs and tests the packages, checks that exactly the five `.nupkg` and three `.snupkg` files for the version were produced, and generates one CycloneDX JSON SBOM per package (`<PackageId>.<Version>.cdx.json`) with the `cyclonedx` tool pinned in `.config/dotnet-tools.json`. The packages and the SBOMs are attached to the workflow run as the `nuget-packages` and `release-sboms` artifacts.
2. **`publish`** (runs in the `nuget` environment) checks the `NUGET_API_KEY` secret, creates [build provenance attestations](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations) for every `.nupkg` and `.snupkg` file, pushes the packages to nuget.org, and attaches the five SBOM files to the GitHub Release for the tag. If the release does not exist yet, it is created with generated release notes; if it already exists, the SBOM assets are uploaded with `--clobber`, so re-running the workflow replaces them.

New packages usually appear on nuget.org within a few minutes, after NuGet has validated and indexed them.

## Verifying a release

Every `.nupkg` and `.snupkg` built by the workflow has a signed build provenance attestation that ties it to the tag and the workflow run that built it.

### Build provenance (workflow artifact copies only)

The attestation covers the exact bytes in the `nuget-packages` artifact of the **Publish to NuGet** run, so verify copies downloaded from that artifact (it is kept for the repository's artifact retention period):

```bash
gh run download <run-id> --repo mrehman29/AutoMapSharp --name nuget-packages --dir nuget-packages
gh attestation verify nuget-packages/AutoMapSharp.1.0.0.nupkg --owner mrehman29
```

`gh attestation verify` does **not** match a `.nupkg` downloaded from nuget.org. When nuget.org ingests a package it adds a repository signature (a `.signature.p7s` file inside the package), which changes the file's SHA-256, so it no longer matches the attested digest.

### nuget.org repository signature

For packages downloaded from nuget.org, check the repository signature that nuget.org added instead:

```bash
dotnet nuget verify --all AutoMapSharp.1.0.0.nupkg
```

### Software bill of materials

The software bill of materials for each package (`<PackageId>.<Version>.cdx.json`, in [CycloneDX](https://cyclonedx.org) JSON format) is attached to the GitHub Release for the version. It lists the package's NuGet dependencies and its project references. Development-only dependencies, such as analyzers referenced with `PrivateAssets="all"`, are usually kept with `"scope": "excluded"`; a dependency that is also required transitively (for example `Microsoft.CodeAnalysis.Analyzers` in `AutoMapSharp.MigrationAnalyzer`) is listed as `"required"`.

## Publishing from your own machine

The workflow is the recommended way, because it builds from a clean checkout of a pushed commit, so Source Link points at real source on GitHub. If you need to publish by hand:

1. Copy `nuget-publish.env.example` to `nuget-publish.env` and replace the placeholder with your key. Git ignores `nuget-publish.env`, so the key stays on your machine.
2. Run the script:

   ```bash
   # Build, test and pack, without pushing anything
   ./scripts/publish-nuget.sh --dry-run

   # Build, test, pack and push
   ./scripts/publish-nuget.sh
   ```

The script can also read the key from the `NUGET_API_KEY` environment variable. It refuses to push while the key is still the placeholder, when `nuget-publish.env` is tracked by git, or when there are uncommitted changes. It uses `--skip-duplicate`, so running it again for a version that is already published does nothing harmful.

## Keeping secrets out of the repository

This repository is public. Never commit an API key, certificate or password.

- **API keys** go in `nuget-publish.env` locally, or in GitHub Actions secrets for the workflow.
- **`.gitignore`** blocks `*.env`, `.env.*`, `*.pfx`, `*.p12`, `*.snk`, `*.key`, `*.pem`, `secrets.json` and local appsettings files.
- **If a key leaks,** delete it on nuget.org straight away and create a new one. Removing it from git history does not make it safe again.

## Things to know

- **A published version cannot be replaced.** You can unlist it on nuget.org, but the same version number can never be pushed again. Fix problems by releasing a new version.
- **Preview versions** such as `1.0.0-preview.1` only show up when users tick "Include prerelease" or pass `--prerelease`.
- **Check the packages locally first.** `./scripts/pack-and-test.sh` puts them in `artifacts/packages`. A `.nupkg` is a zip file, so you can open it to check its contents, or view it in [NuGet Package Explorer](https://github.com/NuGetPackageExplorer/NuGetPackageExplorer).
