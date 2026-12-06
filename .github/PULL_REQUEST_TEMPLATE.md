## Summary

<!-- Describe what this PR changes and why. -->

Fixes #

## Type of Change

- [ ] Bug fix (non-breaking change that fixes an issue)
- [ ] New feature (non-breaking change that adds functionality)
- [ ] Breaking change (requires prior issue discussion; not accepted in 1.x without approval)
- [ ] Documentation / Maintenance / CI

## Testing & Verification

<!-- Describe how you tested these changes (new unit tests, integration/consumer tests, etc.). -->

- [ ] `dotnet restore AutoMapSharp.Core.slnf`
- [ ] `dotnet build AutoMapSharp.Core.slnf -c Release --no-restore` (0 warnings; `TreatWarningsAsErrors` is enabled)
- [ ] `dotnet test tests/AutoMapSharp.Tests/AutoMapSharp.Tests.csproj -c Release --no-build`
- [ ] `AUTOMAPSHARP_PREFER_INTERPRETATION=1 dotnet test tests/AutoMapSharp.Tests/AutoMapSharp.Tests.csproj -c Release --no-build`
- [ ] `AUTOMAPSHARP_DISABLE_GENERATED=1 dotnet test tests/AutoMapSharp.Tests/AutoMapSharp.Tests.csproj -c Release --no-build`
- [ ] `./scripts/pack-and-test.sh` (if packaging, generators, analyzers, or public APIs changed)

## Checklist

- [ ] Unit tests added or updated to cover the changes (including generator / interpreter / fallback parity where applicable).
- [ ] Documentation and XML doc comments (`<summary>`, `<param>`, `<returns>`) added or updated for all public APIs (`CS1591`).
- [ ] `PublicAPI.Unshipped.txt` updated if any public symbol changed (`AutoMapSharp`, `AutoMapSharp.Collections`, `AutoMapSharp.Extensions.DependencyInjection`).
- [ ] `AnalyzerReleases.Unshipped.md` updated if any analyzer diagnostic changed (`AutoMapSharp.Analyzers`, `AutoMapSharp.MigrationAnalyzer`).
- [ ] **No Co-Author Attribution Policy (Strict):** I confirm that every commit reflects a single author identity, and that commits, the PR title, the PR description, and PR comments include **no** `Co-authored-by:` trailers or automated assistant attributions.
