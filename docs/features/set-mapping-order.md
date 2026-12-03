# Mapping Order with `SetMappingOrder`

By default AutoMapSharp maps destination members in declaration order. When one member's mapping reads another destination member (a resolver that reads `destination.Total`, an `If((src, dest) => ...)` condition, or a `UseDestinationValue()` check), that order matters.

`SetMappingOrder(int)` sets the order explicitly. It works the same way as AutoMapper's `SetMappingOrder`.

---

## 1. Configuring the Order

```csharp
using AutoMapSharp;

public class InvoiceModule : MappingModule
{
    public InvoiceModule()
    {
        DefineMap<Invoice, InvoiceDto>()
            // Total is computed first...
            .ForProperty(d => d.Total, o => o.MapSource(s => s.Amount * s.Quantity).SetMappingOrder(1))
            // ...so the resolver can read destination.Total.
            .ForProperty(d => d.Summary, o => o.MapWith<InvoiceSummaryResolver>().SetMappingOrder(2));
    }
}

public class InvoiceSummaryResolver : IPropertyResolver<Invoice, InvoiceDto, string?>
{
    public string? Resolve(Invoice source, InvoiceDto destination, ResolutionContext context)
        => $"Total: {destination.Total}";
}
```

Conditions that read the destination work the same way:

```csharp
DefineMap<Invoice, InvoiceDto>()
    .ForProperty(d => d.Total, o => o.MapSource(s => s.Amount * s.Quantity).SetMappingOrder(-1))
    .ForProperty(d => d.Discount, o => o.If((src, dest) => dest.Total > 100));
```

---

## 2. Ordering Rules

- Members with lower values are mapped first.
- Members without `SetMappingOrder` have order `0`. A negative value runs before them and a positive value runs after them.
- Members with the same order keep their declaration order.
- An order set on a base map is inherited by maps that use `IncludeBase`. If the derived map configures the same member again with `ForProperty`, the derived rule replaces it.

---

## 3. Scope and Limits

- `SetMappingOrder` orders the destination members set by `ForProperty` and by conventions. Constructor parameters (`ForCtorParam`) are always supplied first, when the object is created, and `ForPath` rules always run after the top-level members.
- `ReverseMap` does not copy the order to the reverse map.
- `ProjectOnto<T>()` ignores the order. A projection is a single `MemberInit` expression in which members cannot read each other.
- The source generator does not write code for a map that uses `SetMappingOrder`. The map uses the compiled plan (or the interpreted plan under Native AOT) instead, and `GetPlanInfo` reports why. See [Source generator](source-generator.md).
