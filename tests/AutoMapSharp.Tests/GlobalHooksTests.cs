using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AutoMapSharp.Configuration;
using AutoMapSharp.Exceptions;
using AutoMapSharp.Generated;
using Xunit;

namespace AutoMapSharp.Tests;

/// <summary>
/// ForAllMaps and ForAllPropertyMaps: global (configuration-wide) and module-scoped hooks.
/// </summary>
public class GlobalHooksTests
{
    private static bool GeneratedEnabled =>
        !string.Equals(Environment.GetEnvironmentVariable("AUTOMAPSHARP_DISABLE_GENERATED"), "1", StringComparison.Ordinal);

    public class Person { public int Id { get; set; } public string? Name { get; set; } public List<string>? Tags { get; set; } }
    public class PersonDto { public int Id { get; set; } public string? Name { get; set; } public List<string>? Tags { get; set; } }
    public class Product { public int Id { get; set; } public string? Title { get; set; } public List<int>? Codes { get; set; } }
    public class ProductDto { public int Id { get; set; } public string? Title { get; set; } public List<int>? Codes { get; set; } public int InternalId { get; set; } }

    public class Node { public string Name { get; set; } = ""; public Node? Next { get; set; } }
    public class NodeDto { public string Name { get; set; } = ""; public NodeDto? Next { get; set; } }

    public class Account { public int Id { get; set; } public string? Owner { get; set; } public string? Secret { get; set; } }
    public class AccountDto { public int Id { get; set; } public string? Owner { get; set; } public string? Secret { get; set; } }

    public class Box<T> { public T Value { get; set; } = default!; public string? Label { get; set; } }
    public class BoxDto<T> { public T Value { get; set; } = default!; public string? Label { get; set; } }

    public class PersonModule : MappingModule
    {
        public PersonModule()
        {
            DefineMap<Person, PersonDto>();
        }
    }

    public class ProductModule : MappingModule
    {
        public ProductModule()
        {
            DefineMap<Product, ProductDto>();
        }
    }

    public class ScopedPersonModule : MappingModule
    {
        public ScopedPersonModule()
        {
            DefineMap<Person, PersonDto>();
            ForAllMaps((map, definition) => definition.AllowNullCollections());
            ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(PersonDto.Name), (_, o) => o.UseValue("module"));
        }
    }

    // ---------- ForAllMaps convention overrides ----------

    [Fact]
    public void GlobalForAllMaps_AllowNullCollections_AppliesToInlineAndModuleMaps()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.AddModule<ProductModule>();
            cfg.ForAllMaps((map, definition) => definition.AllowNullCollections());
        });

        var person = engine.Map<Person, PersonDto>(new Person { Id = 1, Tags = null });
        var product = engine.Map<Product, ProductDto>(new Product { Id = 2, Codes = null });

        Assert.Null(person.Tags);
        Assert.Null(product.Codes);
        Assert.True(engine.FindDescriptor(typeof(Person), typeof(PersonDto))!.AllowNullCollections);
        Assert.True(engine.FindDescriptor(typeof(Product), typeof(ProductDto))!.AllowNullCollections);
    }

    [Fact]
    public void WithoutHooks_NullCollectionsBecomeEmpty()
    {
        var engine = new MapEngine(cfg => cfg.DefineMap<Person, PersonDto>());

        Assert.NotNull(engine.Map<Person, PersonDto>(new Person { Tags = null }).Tags);
    }

    [Fact]
    public void GlobalForAllMaps_BeforeAndAfterMap_RunForEveryMap()
    {
        var log = new ConcurrentQueue<string>();
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.AddModule<ProductModule>();
            cfg.ForAllMaps((map, definition) => definition
                .BeforeMap((s, d) => log.Enqueue("before:" + map.DestinationType.Name))
                .AfterMap((s, d, ctx) => log.Enqueue("after:" + d.GetType().Name + ":" + (ctx != null))));
        });

        engine.Map<Person, PersonDto>(new Person { Id = 1 });
        engine.Map<Product, ProductDto>(new Product { Id = 2 });

        Assert.Equal(new[] { "before:PersonDto", "after:PersonDto:True", "before:ProductDto", "after:ProductDto:True" }, log.ToArray());
    }

    [Fact]
    public void GlobalForAllMaps_AfterMap_CanChangeTheDestination()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.ForAllMaps((map, definition) =>
            {
                if (map.DestinationType == typeof(PersonDto))
                {
                    definition.AfterMap((s, d) => ((PersonDto)d).Name = "after");
                }
            });
        });

        Assert.Equal("after", engine.Map<Person, PersonDto>(new Person { Name = "x" }).Name);
    }

    [Fact]
    public void GlobalForAllMaps_MaxDepthAndPreserveReferences()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Node, NodeDto>();
            cfg.ForAllMaps((map, definition) => definition.MaxDepth(5).PreserveReferences());
        });

        var descriptor = engine.FindDescriptor(typeof(Node), typeof(NodeDto))!;
        Assert.Equal(5, descriptor.MaxDepth);
        Assert.True(descriptor.PreserveReferences);

        var node = new Node { Name = "a" };
        node.Next = node;
        var dto = engine.Map<Node, NodeDto>(node);

        Assert.Equal("a", dto.Name);
        Assert.Same(dto, dto.Next);
    }

    [Fact]
    public void ForAllMaps_ReceivesEveryEffectiveMap()
    {
        var seen = new List<(Type, Type)>();
        _ = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.AddModule<ProductModule>();
            cfg.ForAllMaps((map, _) => seen.Add((map.SourceType, map.DestinationType)));
        });

        Assert.Equal(new[] { (typeof(Person), typeof(PersonDto)), (typeof(Product), typeof(ProductDto)) }, seen);
    }

    // ---------- ForAllPropertyMaps: predicate filtering and convention overrides ----------

    [Fact]
    public void GlobalForAllPropertyMaps_FiltersByMemberName()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Product, ProductDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(ProductDto.Title), (_, o) => o.Skip());
        });

        var dto = engine.Map<Product, ProductDto>(new Product { Id = 3, Title = "t" });

        Assert.Equal(3, dto.Id);
        Assert.Null(dto.Title);
        Assert.True(engine.FindDescriptor(typeof(Product), typeof(ProductDto))!.PropertyRules[nameof(ProductDto.Title)].IsIgnored);
    }

    [Fact]
    public void GlobalForAllPropertyMaps_OnlyAddsRulesForMatchingMembers()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Product, ProductDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(ProductDto.Title), (_, o) => o.Skip());
        });

        var rules = engine.FindDescriptor(typeof(Product), typeof(ProductDto))!.PropertyRules;
        Assert.True(rules.ContainsKey(nameof(ProductDto.Title)));
        Assert.False(rules.ContainsKey(nameof(ProductDto.Id)));
        Assert.False(rules.ContainsKey(nameof(ProductDto.Codes)));
    }

    [Fact]
    public void GlobalForAllPropertyMaps_FiltersByMemberType_Fallback()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.DefineMap<Product, ProductDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember is PropertyInfo { PropertyType: var t } && t == typeof(string), (_, o) => o.Fallback("(none)"));
        });

        Assert.Equal("(none)", engine.Map<Person, PersonDto>(new Person { Name = null }).Name);
        Assert.Equal("(none)", engine.Map<Product, ProductDto>(new Product { Title = null }).Title);
        Assert.Equal("set", engine.Map<Person, PersonDto>(new Person { Name = "set" }).Name);
        Assert.Equal(0, engine.Map<Person, PersonDto>(new Person()).Id);
    }

    [Fact]
    public void GlobalForAllPropertyMaps_ValueCondition_IgnoresNullSourceValues()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember is PropertyInfo { PropertyType: var t } && t == typeof(string), (_, o) => o.If((src, dest, value) => value != null));
        });

        var existing = new PersonDto { Name = "keep" };
        engine.Map(new Person { Id = 4, Name = null }, existing);
        Assert.Equal("keep", existing.Name);
        Assert.Equal(4, existing.Id);

        engine.Map(new Person { Name = "new" }, existing);
        Assert.Equal("new", existing.Name);
    }

    [Fact]
    public void GlobalForAllPropertyMaps_ValueConditionWithCurrentDestinationValue()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(PersonDto.Name), (_, o) => o.If((src, dest, value, current) => current == null));
        });

        var existing = new PersonDto { Name = "keep" };
        engine.Map(new Person { Name = "other" }, existing);
        Assert.Equal("keep", existing.Name);

        var fresh = new PersonDto();
        engine.Map(new Person { Name = "other" }, fresh);
        Assert.Equal("other", fresh.Name);
    }

    [Fact]
    public void GlobalForAllPropertyMaps_PreConditionOnSource()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(PersonDto.Name), (_, o) => o.PreCondition(src => ((Person)src).Id > 0));
        });

        Assert.Null(engine.Map<Person, PersonDto>(new Person { Id = 0, Name = "x" }).Name);
        Assert.Equal("y", engine.Map<Person, PersonDto>(new Person { Id = 1, Name = "y" }).Name);
    }

    [Fact]
    public void GlobalForAllPropertyMaps_PreConditionAndIfOnSourceAndDestination()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.DefineMap<Product, ProductDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(PersonDto.Name), (_, o) => o.PreCondition((src, dest) => ((PersonDto)dest).Id == 0));
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(ProductDto.Title), (_, o) => o.If(src => ((Product)src).Id > 0));
        });

        Assert.Null(engine.Map(new Person { Id = 1, Name = "x" }, new PersonDto { Id = 9 }).Name);
        Assert.Null(engine.Map<Product, ProductDto>(new Product { Id = 0, Title = "t" }).Title);
        Assert.Equal("t", engine.Map<Product, ProductDto>(new Product { Id = 1, Title = "t" }).Title);
    }

    [Fact]
    public void GlobalForAllPropertyMaps_UseDestinationValue_AndOverride()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(PersonDto.Tags), (_, o) => o.UseDestinationValue());
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(PersonDto.Name), (_, o) => o.DoNotUseDestinationValue());
        });

        var rules = engine.FindDescriptor(typeof(Person), typeof(PersonDto))!.PropertyRules;
        Assert.True(rules[nameof(PersonDto.Tags)].UseDestinationValue);
        Assert.False(rules[nameof(PersonDto.Name)].UseDestinationValue);

        var tags = new List<string> { "old" };
        var existing = new PersonDto { Tags = tags };
        engine.Map(new Person { Tags = new List<string> { "new" } }, existing);
        Assert.Same(tags, existing.Tags);
    }

    [Fact]
    public void GlobalForAllPropertyMaps_InspectsExplicitRules()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Account, AccountDto>().ForProperty(d => d.Owner, o => o.MapSource(s => "explicit"));
            // Convention override: only string members without an explicit source expression get the constant.
            cfg.ForAllPropertyMaps(p => p.SourceExpression == null && !p.IsIgnored && p.DestinationMember is PropertyInfo { PropertyType: var t } && t == typeof(string),
                (_, o) => o.UseValue("convention"));
        });

        var dto = engine.Map<Account, AccountDto>(new Account { Id = 5, Owner = "o", Secret = "s" });

        Assert.Equal("explicit", dto.Owner);
        Assert.Equal("convention", dto.Secret);
        Assert.Equal(5, dto.Id);
    }

    [Fact]
    public void GlobalForAllPropertyMaps_MapSourceRedirectsMembers()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Product, ProductDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(ProductDto.InternalId), (_, o) => o.MapSource(nameof(Product.Id)));
        });

        Assert.Equal(8, engine.Map<Product, ProductDto>(new Product { Id = 8 }).InternalId);
    }

    [Fact]
    public void ForAllPropertyMaps_LaterHookSeesEarlierHookChanges()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(PersonDto.Name), (_, o) => o.Skip());
            cfg.ForAllPropertyMaps(p => p.IsIgnored, (_, o) => o.UseValue("second"));
        });

        var rule = engine.FindDescriptor(typeof(Person), typeof(PersonDto))!.PropertyRules[nameof(PersonDto.Name)];
        Assert.True(rule.IsIgnored);
        Assert.True(rule.HasConstantValue);
    }

    [Fact]
    public void ForAllHooks_RejectNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new MapEngine(cfg => cfg.ForAllMaps(null!)));
        Assert.Throws<ArgumentNullException>(() => new MapEngine(cfg => cfg.ForAllPropertyMaps(null!, (_, _) => { })));
        Assert.Throws<ArgumentNullException>(() => new MapEngine(cfg => cfg.ForAllPropertyMaps(_ => true, null!)));
        Assert.Throws<ArgumentNullException>(() => new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.ForAllMaps((_, d) => d.BeforeMap((Action<object, object>)null!));
        }));
        Assert.Throws<ArgumentNullException>(() => new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.ForAllPropertyMaps(_ => true, (_, o) => o.If((Func<object, bool>)null!));
        }));
    }

    // ---------- Module scope vs global scope ----------

    [Fact]
    public void ModuleHooks_ApplyOnlyToThatModule()
    {
        var engine = new MapEngine(new ScopedPersonModule(), new ProductModule());

        var person = engine.Map<Person, PersonDto>(new Person { Name = "n", Tags = null });
        var product = engine.Map<Product, ProductDto>(new Product { Title = "t", Codes = null });

        Assert.Equal("module", person.Name);
        Assert.Null(person.Tags);
        Assert.Equal("t", product.Title);
        Assert.NotNull(product.Codes);
    }

    [Fact]
    public void GlobalHooks_RunAfterModuleHooks_AndApplyToAddedModules()
    {
        var order = new List<string>();
        var engine = new MapEngine(cfg =>
        {
            cfg.AddModule(new ScopedPersonModule());
            cfg.AddModule<ProductModule>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name is nameof(PersonDto.Name) or nameof(ProductDto.Title), (rule, o) =>
            {
                order.Add(rule.DestinationMember.Name + ":" + rule.HasConstantValue);
                o.UseValue("global");
            });
        });

        Assert.Equal("global", engine.Map<Person, PersonDto>(new Person { Name = "n" }).Name);
        Assert.Equal("global", engine.Map<Product, ProductDto>(new Product { Title = "t" }).Title);
        // The module hook set a constant before the global hook ran.
        Assert.Contains("Name:True", order);
        Assert.Contains("Title:False", order);
    }

    [Fact]
    public void GlobalHooksFromMappingConfiguration_ApplyAcrossModules()
    {
        var config = new MappingConfiguration(cfg =>
        {
            cfg.AddModule<PersonModule>();
            cfg.AddModule<ProductModule>();
            cfg.ForAllMaps((_, d) => d.AllowNullCollections());
        });

        var engine = config.CreateEngine();
        Assert.Null(engine.Map<Person, PersonDto>(new Person()).Tags);
        Assert.Null(engine.Map<Product, ProductDto>(new Product()).Codes);
    }

    // ---------- IncludeBase, ForPath, ReverseMap, open generics ----------

    public class Shape { public int Id { get; set; } public string? Name { get; set; } }
    public class Circle : Shape { public double Radius { get; set; } }
    public class ShapeDto { public int Id { get; set; } public string? Name { get; set; } }
    public class CircleDto : ShapeDto { public double Radius { get; set; } }

    public class ShapeModule : MappingModule
    {
        public ShapeModule()
        {
            DefineMap<Shape, ShapeDto>().ForProperty(d => d.Name, o => o.MapSource(s => s.Name + "!"));
        }
    }

    public class CircleModule : MappingModule
    {
        public CircleModule()
        {
            DefineMap<Circle, CircleDto>().IncludeBase<Shape, ShapeDto>();
            ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(ShapeDto.Name), (_, o) => o.UseValue("derived"));
        }
    }

    [Fact]
    public void IncludeBase_DoesNotDuplicateForAllMapsCallbacks()
    {
        var count = 0;
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Shape, ShapeDto>();
            cfg.DefineMap<Circle, CircleDto>().IncludeBase<Shape, ShapeDto>();
            cfg.ForAllMaps((_, d) => d.BeforeMap((s, dest) => Interlocked.Increment(ref count)));
        });

        engine.Map<Circle, CircleDto>(new Circle { Id = 1, Radius = 2 });
        Assert.Equal(1, count);
        Assert.Single(engine.FindDescriptor(typeof(Circle), typeof(CircleDto))!.BeforeMapActions);

        engine.Map<Shape, ShapeDto>(new Shape { Id = 1 });
        Assert.Equal(2, count);
    }

    [Fact]
    public void DerivedModuleHook_DoesNotMutateInheritedBaseRule()
    {
        var engine = new MapEngine(new ShapeModule(), new CircleModule());

        Assert.Equal("derived", engine.Map<Circle, CircleDto>(new Circle { Name = "c" }).Name);
        Assert.Equal("s!", engine.Map<Shape, ShapeDto>(new Shape { Name = "s" }).Name);
        Assert.False(engine.FindDescriptor(typeof(Shape), typeof(ShapeDto))!.PropertyRules[nameof(ShapeDto.Name)].HasConstantValue);
    }

    [Fact]
    public void ForAllPropertyMaps_DoesNotMutateTheModuleDefinition()
    {
        var module = new ShapeModule();
        _ = new MapEngine(cfg =>
        {
            cfg.AddModule(module);
            cfg.ForAllPropertyMaps(_ => true, (_, o) => o.Skip());
        });

        var own = module.TypeMaps.Single();
        Assert.False(own.PropertyRules[nameof(ShapeDto.Name)].IsIgnored);

        // A second engine built from the same module without hooks still maps the member.
        var plain = new MapEngine(module);
        Assert.Equal("x!", plain.Map<Shape, ShapeDto>(new Shape { Name = "x" }).Name);
    }

    public class Customer { public string? Name { get; set; } }
    public class OrderForm { public int Id { get; set; } public string? CustomerName { get; set; } }
    public class SpecialOrderForm : OrderForm { }
    public class Order { public int Id { get; set; } public Customer? Customer { get; set; } }
    public class SpecialOrder : Order { }

    public class OrderModule : MappingModule
    {
        public OrderModule()
        {
            DefineMap<OrderForm, Order>()
                .ForProperty(d => d.Customer, o => o.Skip())
                .ForPath(d => d.Customer!.Name, o => o.MapSource(s => s.CustomerName));
        }
    }

    public class SpecialOrderModule : MappingModule
    {
        public SpecialOrderModule()
        {
            DefineMap<SpecialOrderForm, SpecialOrder>().IncludeBase<OrderForm, Order>();
            ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(Customer.Name), (_, o) => o.UseValue("hooked"));
        }
    }

    [Fact]
    public void ForAllPropertyMaps_DoesNotTouchForPathRules()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.AddModule<OrderModule>();
            cfg.AddModule<SpecialOrderModule>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(Customer.Name), (_, o) => o.Skip());
        });

        Assert.Equal("Ann", engine.Map<OrderForm, Order>(new OrderForm { CustomerName = "Ann" }).Customer!.Name);
        Assert.Equal("Bob", engine.Map<SpecialOrderForm, SpecialOrder>(new SpecialOrderForm { CustomerName = "Bob" }).Customer!.Name);

        var pathRule = engine.FindDescriptor(typeof(OrderForm), typeof(Order))!.PathRules.Single().Rule;
        Assert.False(pathRule.IsIgnored);
        Assert.False(pathRule.HasConstantValue);
    }

    public class AccountModule : MappingModule
    {
        public AccountModule()
        {
            DefineMap<Account, AccountDto>().ReverseMap();
        }
    }

    [Fact]
    public void ReverseMap_ReceivesForAllMapsAndForAllPropertyMaps()
    {
        var reverseCalls = 0;
        var engine = new MapEngine(cfg =>
        {
            cfg.AddModule<AccountModule>();
            cfg.ForAllMaps((map, d) =>
            {
                if (map.IsReverseMap) d.AfterMap((s, dest) => Interlocked.Increment(ref reverseCalls));
            });
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(Account.Secret), (_, o) => o.Skip());
        });

        var forward = engine.Map<Account, AccountDto>(new Account { Id = 1, Secret = "s" });
        var back = engine.Map<AccountDto, Account>(new AccountDto { Id = 2, Owner = "o", Secret = "s" });

        Assert.Null(forward.Secret);
        Assert.Null(back.Secret);
        Assert.Equal("o", back.Owner);
        Assert.Equal(1, reverseCalls);
    }

    [Fact]
    public void ReverseMap_InsideForAllMaps_Throws()
    {
        var ex = Assert.Throws<AutoMapSharpConfigurationException>(() => new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.ForAllMaps((_, d) => d.ReverseMap());
        }));

        Assert.Contains("ForAllMaps", ex.Message);
    }

    public class BoxModule : MappingModule
    {
        public BoxModule()
        {
            DefineMap(typeof(Box<>), typeof(BoxDto<>)).BeforeMap((s, d) => throw new InvalidOperationException("template BeforeMap is not propagated"));
            ForAllPropertyMaps(p => p.DestinationMember.Name == "Label", (_, o) => o.UseValue("module"));
        }
    }

    [Fact]
    public void OpenGenericMap_ClosedAtRuntime_ReceivesModuleAndGlobalHooks()
    {
        var afterCount = 0;
        var engine = new MapEngine(cfg =>
        {
            cfg.AddModule<BoxModule>();
            cfg.ForAllMaps((map, d) =>
            {
                if (map.SourceType.IsGenericType) d.AfterMap((s, dest) => Interlocked.Increment(ref afterCount));
            });
        });

        var ints = engine.Map<Box<int>, BoxDto<int>>(new Box<int> { Value = 3, Label = "x" });
        var strings = engine.Map<Box<string>, BoxDto<string>>(new Box<string> { Value = "v", Label = "y" });

        Assert.Equal(3, ints.Value);
        Assert.Equal("module", ints.Label);
        Assert.Equal("v", strings.Value);
        Assert.Equal("module", strings.Label);
        Assert.Equal(2, afterCount);

        // Only the hook's AfterMap is present: the template-level BeforeMap is not carried to closed maps.
        var closed = engine.FindDescriptor(typeof(Box<int>), typeof(BoxDto<int>))!;
        Assert.Empty(closed.BeforeMapActions);
        Assert.Single(closed.AfterMapActions);
    }

    public class WidgetBase<T> { public T Value { get; set; } = default!; }
    public class WidgetDtoBase<T> { public T Value { get; set; } = default!; }
    public class RedWidget : WidgetBase<int> { public string? Color { get; set; } }
    public class RedWidgetDto : WidgetDtoBase<int> { public string? Color { get; set; } }

    public class WidgetModule : MappingModule
    {
        public WidgetModule()
        {
            DefineMap(typeof(WidgetBase<>), typeof(WidgetDtoBase<>));
            DefineMap(typeof(RedWidget), typeof(RedWidgetDto)).IncludeBase(typeof(WidgetBase<int>), typeof(WidgetDtoBase<int>));
        }
    }

    [Fact]
    public void IncludeBase_OnClosedGenericBase_DoesNotDuplicateForAllMapsCallbacks()
    {
        var before = 0;
        var after = 0;
        var engine = new MapEngine(cfg =>
        {
            cfg.AddModule<WidgetModule>();
            cfg.ForAllMaps((_, d) => d
                .BeforeMap((s, dest) => Interlocked.Increment(ref before))
                .AfterMap((s, dest) => Interlocked.Increment(ref after)));
        });

        var derived = engine.FindDescriptor(typeof(RedWidget), typeof(RedWidgetDto))!;
        Assert.Single(derived.BeforeMapActions);
        Assert.Single(derived.AfterMapActions);

        var dto = engine.Map<RedWidget, RedWidgetDto>(new RedWidget { Value = 7, Color = "red" });
        Assert.Equal(7, dto.Value);
        Assert.Equal("red", dto.Color);
        Assert.Equal(1, before);
        Assert.Equal(1, after);

        var closedBase = engine.FindDescriptor(typeof(WidgetBase<int>), typeof(WidgetDtoBase<int>))!;
        Assert.Single(closedBase.BeforeMapActions);
        engine.Map<WidgetBase<int>, WidgetDtoBase<int>>(new WidgetBase<int> { Value = 1 });
        Assert.Equal(2, before);
        Assert.Equal(2, after);
    }

    [Fact]
    public void IncludeBase_OnConcreteBase_StillInheritsExplicitCallbacks()
    {
        var baseCalls = 0;
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Shape, ShapeDto>().BeforeMap((s, d) => Interlocked.Increment(ref baseCalls));
            cfg.DefineMap<Circle, CircleDto>().IncludeBase<Shape, ShapeDto>();
        });

        engine.Map<Circle, CircleDto>(new Circle());
        Assert.Equal(1, baseCalls);
    }

    [Fact]
    public async Task ConcurrentFirstLookupOfClosedGeneric_RunsHooksOnce()
    {
        for (int round = 0; round < 20; round++)
        {
            var hookRuns = 0;
            var engine = new MapEngine(cfg =>
            {
                cfg.AddModule<BoxModule>();
                cfg.ForAllMaps((map, _) =>
                {
                    if (map.SourceType == typeof(Box<Guid>)) Interlocked.Increment(ref hookRuns);
                });
            });

            using var barrier = new Barrier(8);
            var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            {
                barrier.SignalAndWait();
                return engine.FindDescriptor(typeof(Box<Guid>), typeof(BoxDto<Guid>));
            })));

            Assert.Equal(1, hookRuns);
            Assert.All(results, r => Assert.Same(results[0], r));
        }
    }

    // ---------- Thread-safe compilation ----------

    [Fact]
    public async Task ConcurrentCompileAndMap_WithHooks_IsConsistent()
    {
        var afterCount = 0;
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>();
            cfg.AddModule<ProductModule>();
            cfg.AddModule<BoxModule>();
            cfg.ForAllMaps((map, d) => d.AllowNullCollections().AfterMap((s, dest) => Interlocked.Increment(ref afterCount)));
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(ProductDto.InternalId), (_, o) => o.UseValue(99));
        });

        var start = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 16).Select(i => Task.Run(() =>
        {
            start.Wait();
            for (int n = 0; n < 50; n++)
            {
                if (n % 10 == 0) engine.CompileMappings();

                var person = engine.Map<Person, PersonDto>(new Person { Id = n, Name = "p", Tags = null });
                Assert.Equal(n, person.Id);
                Assert.Null(person.Tags);

                var product = engine.Map<Product, ProductDto>(new Product { Id = n });
                Assert.Equal(99, product.InternalId);
                Assert.Null(product.Codes);

                var box = (i % 3) switch
                {
                    0 => (object)engine.Map<Box<int>, BoxDto<int>>(new Box<int> { Value = n }).Label!,
                    1 => engine.Map<Box<long>, BoxDto<long>>(new Box<long> { Value = n }).Label!,
                    _ => engine.Map<Box<string>, BoxDto<string>>(new Box<string> { Value = "s" }).Label!
                };
                Assert.Equal("module", box);
            }
        })).ToArray();

        start.Set();
        await Task.WhenAll(tasks);

        Assert.Equal(16 * 50 * 3, Volatile.Read(ref afterCount));
        foreach (var pair in new[] { typeof(int), typeof(long), typeof(string) })
        {
            var closed = engine.FindDescriptor(typeof(Box<>).MakeGenericType(pair), typeof(BoxDto<>).MakeGenericType(pair))!;
            Assert.Single(closed.AfterMapActions);
        }
    }

    // ---------- Validation, generated-code fallback, ConvertUsing ----------

    [Fact]
    public void Validation_PassesWhenForAllPropertyMapsSkipsUnmappedMember()
    {
        var withoutHook = new MapEngine(cfg => cfg.DefineMap<Product, ProductDto>());
        Assert.Throws<AutoMapSharpConfigurationException>(() => withoutHook.AssertConfigurationIsValid());

        var withHook = new MapEngine(cfg =>
        {
            cfg.DefineMap<Product, ProductDto>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(ProductDto.InternalId), (_, o) => o.Skip());
        });
        withHook.AssertConfigurationIsValid();
    }

    public class GenAccount { public int Id { get; set; } public string? Owner { get; set; } public string? Secret { get; set; } }
    public class GenAccountDto { public int Id { get; set; } public string? Owner { get; set; } public string? Secret { get; set; } }

    public class GeneratedAccountModule : MappingModule
    {
        public GeneratedAccountModule()
        {
            DefineMap<GenAccount, GenAccountDto>();
        }
    }

    [Fact]
    public void GeneratedMap_WithoutHooks_UsesGeneratedCode()
    {
        var engine = new MapEngine(new GeneratedAccountModule());

        var info = engine.GetPlanInfo(typeof(GenAccount), typeof(GenAccountDto));

        if (GeneratedEnabled) Assert.Equal(MapPlanKind.Generated, info.Kind);
        else Assert.NotEqual(MapPlanKind.Generated, info.Kind);
    }

    [Fact]
    public void GeneratedMap_FallsBack_WhenForAllMapsAddsBeforeMap()
    {
        var calls = 0;
        var engine = new MapEngine(cfg =>
        {
            cfg.AddModule<GeneratedAccountModule>();
            cfg.ForAllMaps((_, d) => d.BeforeMap((s, dest) => Interlocked.Increment(ref calls)));
        });

        var dto = engine.Map<GenAccount, GenAccountDto>(new GenAccount { Id = 1, Owner = "o" });
        var info = engine.GetPlanInfo(typeof(GenAccount), typeof(GenAccountDto));

        Assert.Equal("o", dto.Owner);
        Assert.Equal(1, calls);
        Assert.NotEqual(MapPlanKind.Generated, info.Kind);
        if (GeneratedEnabled)
        {
            Assert.Equal("generated code was not used because the map has BeforeMap or AfterMap callbacks", info.Reason);
        }
    }

    [Fact]
    public void GeneratedMap_FallsBack_WhenForAllPropertyMapsChangesAMember()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.AddModule<GeneratedAccountModule>();
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(GenAccountDto.Secret), (_, o) => o.Skip());
            cfg.ForAllPropertyMaps(p => p.DestinationMember.Name == nameof(GenAccountDto.Owner), (_, o) => o.If(src => ((GenAccount)src).Id > 0));
        });

        var dto = engine.Map<GenAccount, GenAccountDto>(new GenAccount { Id = 0, Owner = "o", Secret = "s" });
        var info = engine.GetPlanInfo(typeof(GenAccount), typeof(GenAccountDto));

        Assert.Null(dto.Secret);
        Assert.Null(dto.Owner);
        Assert.NotEqual(MapPlanKind.Generated, info.Kind);
        if (GeneratedEnabled)
        {
            Assert.Contains("is configured differently at run time", info.Reason);
        }
    }

    [Fact]
    public void GeneratedMap_KeepsGeneratedCode_WhenForAllMapsOnlySetsRuntimeOptions()
    {
        var engine = new MapEngine(cfg =>
        {
            cfg.AddModule<GeneratedAccountModule>();
            cfg.ForAllMaps((_, d) => d.AllowNullCollections().MaxDepth(4));
        });

        var info = engine.GetPlanInfo(typeof(GenAccount), typeof(GenAccountDto));

        Assert.Equal("o", engine.Map<GenAccount, GenAccountDto>(new GenAccount { Owner = "o" }).Owner);
        if (GeneratedEnabled)
        {
            Assert.Equal(MapPlanKind.Generated, info.Kind);
        }
    }

    [Fact]
    public void ConvertUsingMap_ShortCircuitsForAllMapsCallbacks()
    {
        var calls = 0;
        var engine = new MapEngine(cfg =>
        {
            cfg.DefineMap<Person, PersonDto>().ConvertUsing(s => new PersonDto { Name = "converted" });
            cfg.ForAllMaps((_, d) => d.BeforeMap((s, dest) => calls++).AfterMap((s, dest) => calls++));
        });

        Assert.Equal("converted", engine.Map<Person, PersonDto>(new Person { Name = "x" }).Name);
        Assert.Equal(0, calls);
    }
}
