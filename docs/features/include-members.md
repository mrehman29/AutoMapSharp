# IncludeMembers

`IncludeMembers` inlines the members of child objects on the source, so they map onto the destination by convention without one `ForProperty` per member.

```csharp
public class Order { public int Id { get; set; } public Customer? Customer { get; set; } public Shipping? Shipping { get; set; } }
public class Customer { public string Name { get; set; } = ""; public string Email { get; set; } = ""; }
public class Shipping { public string Carrier { get; set; } = ""; public Address? Address { get; set; } }

public class OrderDto
{
    public int Id { get; set; }
    public string? Name { get; set; }        // <- Customer.Name
    public string? Email { get; set; }       // <- Customer.Email
    public string? Carrier { get; set; }     // <- Shipping.Carrier
    public string? AddressCity { get; set; } // <- Shipping.Address.City (flattened inside the child)
}

public class OrderModule : MappingModule
{
    public OrderModule()
    {
        DefineMap<Order, OrderDto>().IncludeMembers(s => s.Customer, s => s.Shipping);
    }
}
```

* **Precedence.** `ForProperty`, `[SkipMap]` and `[SourceMember]` win. Then members of the source type itself, including naming conventions, extension methods and flattening. Then each included child, in the order given, across one or more `IncludeMembers` calls.
* **Matching in a child** uses the same rules as the source type: names, naming conventions, prefixes and suffixes, and flattening.
* **Null children** give the destination member its default value, or the `Fallback` value if one is configured. The match is decided by type, not by value, so a null first child does not fall through to the second.
* **Member chains.** `IncludeMembers(s => s.Child.GrandChild)` inlines a nested object. Every step is null-checked.
* **Properties and fields** can be included. Struct children are read directly.
* **Constructors and records.** Constructor parameters are matched through included members too.
* **IncludeBase** inherits a base map's included members. The derived map's own included members are tried first.
* **Validation.** `AssertConfigurationIsValid()` treats members supplied by an included child as mapped, for `MemberList.Destination` and `MemberList.Source`.
* **Projections.** `ProjectOnto` reads included members through the child navigation, for example `o.Customer.Name`.
* **Source generator and analyzers.** The generator emits null-safe reads through the child, so maps whose included members are declared on the map itself run as generated code and in Native AOT. Members supplied only by an `IncludeBase` base map's `IncludeMembers` use a runtime plan, which is not supported under Native AOT. AMS001 does not report members an included child supplies, and AMS002 checks their types.

## Not supported

* Rules from a separate `DefineMap<Child, Destination>()` are not merged in: members are matched by convention on the child type.
* `IncludeMembers` is only on the generic `DefineMap<S, D>()`, not on open generic maps.
* `ReverseMap()` does not reverse `IncludeMembers`. Use `ForPath` on the reverse map to fill a child.

## AutoMapper Migration Guide

| AutoMapper | AutoMapSharp |
|---|---|
| `CreateMap<Order, OrderDto>().IncludeMembers(s => s.Customer)` | `DefineMap<Order, OrderDto>().IncludeMembers(s => s.Customer)` |

AutoMapper also requires a `CreateMap<Customer, OrderDto>(MemberList.None)` for each child. AutoMapSharp does not.
