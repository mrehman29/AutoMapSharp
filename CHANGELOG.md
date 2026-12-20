# Changelog

All notable changes to AutoMapSharp are listed here. The project follows [Semantic Versioning](https://semver.org/).

## 1.0.0 (unreleased)

- Added AMS004 for unused source members when source member validation is enabled, with an IDE exclusion fix.
- Expanded source generator coverage for Native AOT polymorphic hierarchies and typed dictionary member key/value conversions.
- `Include` dispatch selects the most-derived matching type regardless of registration order.
- Mapping into an existing destination with a derived source now maps into that destination using the most specific compatible `Include`/`IncludeAllDerived` map, instead of allocating a new object.
- Added a nightly fuzz and stress suite (`tests/AutoMapSharp.FuzzTests`, `.github/workflows/nightly-fuzz.yml`) for cyclic, shared and deeply nested graphs in every engine mode, with seed replay and a failure issue alert. PR CI builds it but does not run it ([#29](https://github.com/mrehman29/AutoMapSharp/issues/29)).
- Polymorphic dispatch in `Map` prefers a strictly more derived source type (including interfaces) before comparing destination depth. Projection (`ProjectTo`) dispatch is unchanged.
- `UseValue(null)` on a non-nullable value-type member now throws `AutoMapSharpConfigurationException` at configuration/freeze/closure time instead of failing at map time; null constants remain valid for nullable value-type and reference-type members ([#76](https://github.com/mrehman29/AutoMapSharp/issues/76)).

The first stable release of AutoMapSharp. This section is finalized when the release is tagged.

- **Stable versioning.** Promoted from preview to 1.0.0. From this release on, AutoMapSharp follows Semantic Versioning 2.0.
- **Public API frozen.** The public API is kept backwards compatible, both binary and source, for every 1.x release.
- **Packages.** The mapping engine, `AutoMapSharp.Extensions.DependencyInjection`, `AutoMapSharp.Collections`, `AutoMapSharp.MigrationAnalyzer` and the `dotnet-automapsharp-migrate` tool all ship as 1.0.0.
- **Public API baseline.** The public API of `AutoMapSharp`, `AutoMapSharp.Collections` and `AutoMapSharp.Extensions.DependencyInjection` is recorded in `PublicAPI.Shipped.txt` and checked on every build by `Microsoft.CodeAnalysis.PublicApiAnalyzers`, so an accidental breaking change fails the build.
- **Diagnostics frozen.** AMS001 to AMS003 and AMSMIG001 to AMSMIG008 are recorded in `AnalyzerReleases.Shipped.md` (Roslyn analyzer release tracking), and each diagnostic now links to its documentation.
- **XML documentation.** Every public type and member is documented, and a missing comment now fails the build.
- **`IncludeMembers`.** `DefineMap<S, D>().IncludeMembers(s => s.Child, ...)` inlines the members of child objects onto the destination, in compiled, interpreted and generated maps, projections, validation and the AMS001/AMS002 analyzers ([#13](https://github.com/mrehman29/AutoMapSharp/issues/13)).
- **Member value resolvers.** Added `IMemberValueResolver<TSource, TDestination, TSourceMember, TDestMember>` support for `ForProperty` and `ForPath`.
- **`SetMappingOrder`.** `ForProperty(d => d.X, o => o.SetMappingOrder(n))` sets the order in which destination members are mapped, so a resolver or condition can read a member mapped before it. Lower values run first, unconfigured members have order 0, and ties keep declaration order ([#15](https://github.com/mrehman29/AutoMapSharp/issues/15)).
- **`ForAllMaps` and `ForAllPropertyMaps`.** Global hooks on `IMappingConfigurationBuilder` and module-scoped hooks on `MappingModule` apply cross-cutting configuration to every map or to the destination members a predicate selects. `IMappingDefinition` gains `AllowNullCollections`, `BeforeMap` and `AfterMap`, and `IMemberOptions` gains `If`, `PreCondition`, `Fallback`, `UseDestinationValue` and `DoNotUseDestinationValue`. See [Global hooks](docs/features/global-hooks.md) ([#14](https://github.com/mrehman29/AutoMapSharp/issues/14)).

## 1.0.0-preview.1

The first public preview of AutoMapSharp, a free and MIT-licensed object mapper for .NET.

### Packages

| Package | What it is for |
|---|---|
| `AutoMapSharp` | The mapping engine, with the source generator and compile-time analyzers built in |
| `AutoMapSharp.Extensions.DependencyInjection` | One-line registration with `Microsoft.Extensions.DependencyInjection` |
| `AutoMapSharp.Collections` | Merging collections by key, a replacement for AutoMapper.Collection |
| `AutoMapSharp.MigrationAnalyzer` | IDE warnings and quick fixes that rewrite AutoMapper code |
| `dotnet-automapsharp-migrate` | A command-line tool that applies the same rewrites to a whole folder |

### Highlights

- **Familiar API.** Mapping modules, `DefineMap`, `ForProperty`, `ForPath`, `ForCtorParam`, `ReverseMap` with unflattening, open generic maps and inline configuration.
- **Customization.** Property resolvers, type converters, value converters, conditions and pre-conditions, fallbacks, transforms, lifecycle callbacks and mapping actions resolved from DI.
- **Inheritance.** `Include`, `IncludeBase`, `IncludeAllDerived` and `As<T>()`.
- **Collections and dictionaries.** Lists, arrays, sets, immutable collections, dictionaries and `ExpandoObject`, with in-place updates of existing collections.
- **Query projection.** `ProjectOnto<T>()` for EF Core, with parameters, explicit expansion, fallbacks as `COALESCE`, inheritance and depth limits.
- **Validation.** `AssertConfigurationIsValid()` checks members, types, constructors and nested maps.
- **Performance.** Every map is compiled once into an expression tree. A source generator writes typed code for eligible maps, which makes the first call faster and lets those maps run under Native AOT.
- **Tooling.** Analyzers AMS001 to AMS003, a migration analyzer with quick fixes, and a migration tool.
- **Targets.** .NET Standard 2.0, .NET 8 and .NET 9.

### Before you upgrade from AutoMapper

Read the [migration guide](MIGRATION_GUIDE.md). It has a side-by-side API table and lists the few places where behavior differs. Check [KNOWN_ISSUES.md](KNOWN_ISSUES.md) and the [parity matrix](docs/automapper-parity-matrix.md) for what is and is not supported yet.
