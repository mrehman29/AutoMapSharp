# Global Hooks: `ForAllMaps` and `ForAllPropertyMaps`

`ForAllMaps` and `ForAllPropertyMaps` apply one piece of configuration to many maps at once. Use them for
cross-cutting conventions, such as allowing null collections everywhere or skipping every member named `InternalId`.

```csharp
var engine = new MapEngine(cfg =>
{
    cfg.AddModule<OrderModule>();
    cfg.AddModule<CustomerModule>();

    // Runs once for every map, in every module.
    cfg.ForAllMaps((map, definition) => definition
        .AllowNullCollections()
        .AfterMap((source, destination) => Audit.Record(map.DestinationType, destination)));

    // Runs for every destination property or field the predicate selects.
    cfg.ForAllPropertyMaps(
        rule => rule.DestinationMember.Name == "InternalId",
        (rule, options) => options.Skip());
});
```

## Global and module scope

| Where the hook is registered | Maps it applies to |
|---|---|
| `cfg.ForAllMaps` / `cfg.ForAllPropertyMaps` in `new MappingConfiguration(cfg => ...)` or `new MapEngine(cfg => ...)` | Every map in the configuration: inline maps and maps from `AddModule`, `AddModules` and `AddAttributeMaps` |
| `ForAllMaps` / `ForAllPropertyMaps` in a `MappingModule` constructor | Only the maps defined in that module |

```csharp
public class BillingModule : MappingModule
{
    public BillingModule()
    {
        DefineMap<Invoice, InvoiceDto>();
        DefineMap<Payment, PaymentDto>();

        ForAllPropertyMaps(
            rule => rule.DestinationMember is PropertyInfo { PropertyType: var t } && t == typeof(string),
            (rule, options) => options.Fallback(""));
    }
}
```

For each map, hooks run in this order:

1. Module `ForAllMaps` hooks, then global `ForAllMaps` hooks.
2. Module `ForAllPropertyMaps` hooks, then global `ForAllPropertyMaps` hooks.

All `ForAllMaps` hooks run before any `ForAllPropertyMaps` hook, whatever order they were registered in, so a property
hook sees, and can override, a `ForProperty` rule that a `ForAllMaps` hook set. Within one kind, module hooks run before
global hooks, so a global hook sees and can override what a module hook did. Registration order applies only among
hooks of the same kind and scope.

## When hooks run

Hooks run once per map while the engine is built, after module settings are applied and `IncludeBase` rules are
merged. Open generic maps are closed on first use, and the hooks run for each closed pair at that point, under a lock.
Hooks never run again after a map is published, so the configuration stays immutable and plan compilation in
`MapEngine` is thread-safe.

* A derived map that uses `IncludeBase` gets each `ForAllMaps` callback once, not once from the base map and again for
  itself. This also holds when the base pair exists only as a closed open generic map.
* For each closed open generic pair, hooks run once, even when several threads look the pair up for the first time together.
* A change a hook makes to one map's member rule never changes the base map or the module's own definition.
* Maps created with `ReverseMap()` receive the hooks too. `TypeMappingDescriptor.IsReverseMap` tells them apart.
* Calling `ReverseMap()` inside `ForAllMaps` throws `AutoMapSharpConfigurationException`, because no new maps can be registered at that point.
* Calling `IncludeBase(...)` inside `ForAllMaps` has no effect, because base maps are merged before hooks run. `Include(...)`
  does take effect, because derived pairs are read when mapping.
* Template-level `BeforeMap`/`AfterMap` on an open generic map are not carried to its closed maps; hooks are.

## `ForAllMaps`

The callback receives the effective `TypeMappingDescriptor` (read it to decide what to do) and an `IMappingDefinition`
that changes the map:

| Method | Effect |
|---|---|
| `AllowNullCollections(bool)` | Null source collections map to null |
| `BeforeMap(...)`, `AfterMap(...)` | Callbacks with `(object source, object destination)` or `(source, destination, ResolutionContext)` |
| `MaxDepth(int)`, `PreserveReferences(bool)` | Recursion limits and reference preservation |
| `ForProperty(name, options)` | Configures one member by name |
| `ValidateMembers(MemberList)` | Chooses which members validation checks |

A map that uses `ConvertUsing` is mapped by its converter, so `BeforeMap`/`AfterMap` callbacks added by a hook do not run
for it, the same as callbacks added to the map directly.

## `ForAllPropertyMaps`

The predicate receives a `PropertyRule` for every top-level destination property and field of each map. Members with no
explicit configuration get a fresh rule, which is only added to the map when the predicate returns true. The predicate
can read `DestinationMember`, `IsIgnored`, `SourceExpression`, `HasConstantValue` and the other rule properties, so it can
target only members that conventions map:

```csharp
cfg.ForAllPropertyMaps(
    rule => rule.SourceExpression == null && !rule.IsIgnored && rule.DestinationMember.Name.EndsWith("Utc"),
    (rule, options) => options.If((source, destination, value) => value != null));
```

| `IMemberOptions` method | Effect |
|---|---|
| `Skip()` | Skips the member |
| `MapSource(name)` | Reads another source member |
| `UseValue(value)` | Writes a constant |
| `If(...)` | Condition on the source, source and destination, or the resolved value (and current destination value) |
| `PreCondition(...)` | Condition evaluated before the value is resolved |
| `Fallback(value)` | Value used when the source value is null |
| `UseDestinationValue()`, `DoNotUseDestinationValue()` | Keeps or replaces the existing destination value |

`ForAllPropertyMaps` does not visit `ForPath` rules or `ForCtorParam` rules, matching AutoMapper.

A member skipped by `ForAllPropertyMaps` counts as configured, so `AssertConfigurationIsValid()` does not report it.

## Null constants on value-type members

Both hook routes reject `UseValue(null)` on a non-nullable value-type member at configuration time (at freeze for
hooks, or at closure for open generic maps), naming the member and its type, exactly like calling `UseValue(null)`
directly:

```csharp
cfg.ForAllMaps((map, definition) =>
    definition.ForProperty("Id", o => o.UseValue(null)));   // throws AutoMapSharpConfigurationException

cfg.ForAllPropertyMaps(
    rule => rule.DestinationMember.Name == "Id",
    (rule, options) => options.UseValue(null));             // throws AutoMapSharpConfigurationException
```

A hook whose predicate matches value-type members throws when the map is built: at freeze for closed maps, or at
closure for open generic maps. Filter the predicate by member type to keep the hook valid for closed maps. For a member
that an open generic template configures, the predicate receives the open generic parameter. This filter does not
exclude that member, so the hook throws when the template closes over a value type:

```csharp
cfg.ForAllPropertyMaps(
    rule => rule.DestinationMember is PropertyInfo { PropertyType: var t } &&
            !(t.IsValueType && Nullable.GetUnderlyingType(t) == null),
    (rule, options) => options.UseValue(null));
```

A `null` constant remains valid for nullable value-type (`int?`) and reference-type (`string`, `object`) members.

## Source generator and Native AOT

Generated code is used only while the runtime map matches what was generated. When a hook adds `BeforeMap`/`AfterMap`
or changes a member (`Skip`, `If`, `Fallback`, `UseValue` and so on), `GetPlanInfo` reports the reason and the engine
uses the compiled or interpreted plan. Hooks that only set `AllowNullCollections`, `MaxDepth` or `PreserveReferences`
keep the generated code, which reads those settings at run time. The Roslyn analyzers do not evaluate hook delegates.

## AutoMapper Migration Guide

| AutoMapper | AutoMapSharp |
|---|---|
| `cfg.ForAllMaps((typeMap, map) => ...)` | `cfg.ForAllMaps((map, definition) => ...)` |
| `cfg.ForAllPropertyMaps(pm => ..., (pm, opt) => ...)` | `cfg.ForAllPropertyMaps(rule => ..., (rule, options) => ...)` |
| `ForAllMaps` in a `Profile` | `ForAllMaps` in a `MappingModule` (module-scoped) |
