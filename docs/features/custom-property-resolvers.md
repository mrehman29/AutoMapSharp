# Custom Property Resolvers (`IPropertyResolver`)

For resolvers that need a particular source member as well as the parent objects, implement `IMemberValueResolver<TSource, TDestination, TSourceMember, TDestMember>` and configure `MapWith<TResolver, TSourceMember>(s => s.Member)`. The `destMember` argument receives the current readable destination property value when mapping onto an existing object; when creating a destination, mapping a `ForPath`, or resolving a constructor-backed property, it receives `default(TDestMember)`. Null intermediate source member chains are evaluated safely. Assembly scanning registers these resolver implementations for DI.

```csharp
public sealed class NameResolver : IMemberValueResolver<Person, PersonDto, string, string>
{
    public string Resolve(Person source, PersonDto destination, string sourceMember, string destMember, ResolutionContext context) =>
        $"{sourceMember} ({destMember})";
}

DefineMap<Person, PersonDto>()
    .ForProperty(d => d.Name, o => o.MapWith<NameResolver, string>(s => s.Name));
```

Member value resolvers execute arbitrary .NET code. Generated maps therefore fall back to runtime plans, which can limit Native AOT support; see [Native AOT and trimming](native-aot-and-trimming.md) and diagnostic AMS100.

AutoMapSharp provides `IPropertyResolver<TSource, TDestination, TDestMember>` to enable complex property-level calculation logic that requires access to the runtime `ResolutionContext`, existing destination object state, or external services injected via the dependency injection container (`IServiceProvider`).

---

## 1. Defining a Custom Resolver

Implement `IPropertyResolver<TSource, TDestination, TDestMember>`:

```csharp
using System;
using AutoMapSharp;

public class OrderTaxResolver : IPropertyResolver<OrderSource, OrderDto, decimal>
{
    private readonly ITaxRateService _taxService;

    // Injected via ASP.NET Core / Microsoft.Extensions.DependencyInjection
    public OrderTaxResolver(ITaxRateService taxService)
    {
        _taxService = taxService;
    }

    public decimal Resolve(OrderSource source, OrderDto destination, ResolutionContext context)
    {
        decimal rate = _taxService.GetStateTaxRate(source.ShippingState);
        return Math.Round(source.Subtotal * rate, 2);
    }
}
```

---

## 2. Registering with the Fluent API

Use `.MapWith<TResolver>()` inside `.ForProperty(...)`:

```csharp
using AutoMapSharp;

public class BillingModule : MappingModule
{
    public BillingModule()
    {
        DefineMap<OrderSource, OrderDto>()
            .ForProperty(d => d.CalculatedTax, opt => opt.MapWith<OrderTaxResolver>());
    }
}
```

---

## 3. Dependency Injection Configuration

Register the services your resolver needs. Assembly scanning registers the resolver itself:

```csharp
builder.Services.AddTransient<ITaxRateService, TaxRateService>();
builder.Services.AddAutoMapSharp(typeof(Program).Assembly);
```

The engine creates `OrderTaxResolver` from the current scope for each map, so it can depend on scoped services. A resolver that is not registered is created with its parameterless constructor, or with constructor parameters supplied by the container. See [Dependency Injection](dependency-injection.md).

---

## 4. AutoMapper Migration Guide

| AutoMapper Concept | AutoMapSharp Equivalent | Notes |
| :--- | :--- | :--- |
| `IValueResolver<TSource, TDestination, TDestMember>` | `IPropertyResolver<TSource, TDestination, TDestMember>` | Drop-in equivalent signature |
| `.ForMember(d => d.Tax, opt => opt.MapFrom<TaxResolver>())` | `.ForProperty(d => d.Tax, opt => opt.MapWith<TaxResolver>())` | Strongly typed and validated |
| `IMemberValueResolver<TSource, TDestination, TSourceMember, TDestMember>` / `.MapFrom<MyResolver, TSourceMember>(s => s.Prop)` | `IMemberValueResolver<TSource, TDestination, TSourceMember, TDestMember>` / `.MapWith<MyResolver, TSourceMember>(s => s.Prop)` | The two-type-argument resolver form must be migrated manually; `AutoMapperMigrator` diagnostic `AMSMIG005` only rewrites zero-argument `.MapFrom<TResolver>()`. |
| Resolvers registered in DI | Resolvers registered in DI (`AddTransient`) | Exact same DI registration pattern |
| `ResolutionContext.Items` | `ResolutionContext.Items` | Supported for cross-operation state passing |
