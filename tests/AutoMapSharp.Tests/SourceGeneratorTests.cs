using System;
using System.Collections.Generic;
using AutoMapSharp.Generated;
using Xunit;

namespace AutoMapSharp.Tests;

/// <summary>
/// The source generator. This project references the generator, so eligible maps in every test
/// class run through generated code. CI also runs the whole suite with AUTOMAPSHARP_DISABLE_GENERATED=1 to compare.
/// </summary>
public class SourceGeneratorTests
{
    private static bool GeneratedEnabled =>
        !string.Equals(Environment.GetEnvironmentVariable("AUTOMAPSHARP_DISABLE_GENERATED"), "1", StringComparison.Ordinal);

    public class Address { public string City { get; set; } = ""; }
    public class Customer { public int Id { get; set; } public string Name { get; set; } = ""; public Address? Address { get; set; } public int? Rating { get; set; } }
    public class CustomerDto { public int Id { get; set; } public string Name { get; set; } = ""; public string? AddressCity { get; set; } public long Rating { get; set; } public string? Note { get; set; } }

    public class GeneratedModule : MappingModule
    {
        public GeneratedModule()
        {
            DefineMap<Customer, CustomerDto>().ForProperty(d => d.Note, o => o.UseValue("generated"));
        }
    }

    public class NotGeneratedModule : MappingModule
    {
        public NotGeneratedModule()
        {
            ValueTransformers.Add<string>(s => s?.ToUpperInvariant()!);
            DefineMap<Address, CustomerDto>().ForProperty(d => d.Name, o => o.MapSource(a => a.City));
        }
    }

    [Fact]
    public void SimpleMap_UsesGeneratedCode()
    {
        var engine = new MapEngine(new GeneratedModule());

        var info = engine.GetPlanInfo(typeof(Customer), typeof(CustomerDto));
        var dto = engine.Map<Customer, CustomerDto>(new Customer { Id = 7, Name = "Ann", Address = new Address { City = "Oslo" }, Rating = 4 });

        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, info.Kind);
        Assert.Equal(7, dto.Id);
        Assert.Equal("Oslo", dto.AddressCity);
        Assert.Equal(4L, dto.Rating);
        Assert.Equal("generated", dto.Note);
    }

    [Fact]
    public void MapWithUnsupportedOptions_UsesCompiledPlanAndSaysWhy()
    {
        var engine = new MapEngine(new NotGeneratedModule());

        var info = engine.GetPlanInfo(typeof(Address), typeof(CustomerDto));

        Assert.NotEqual(MapPlanKind.Generated, info.Kind);
        Assert.False(string.IsNullOrEmpty(info.Reason));
        Assert.Equal("OSLO", engine.Map<Address, CustomerDto>(new Address { City = "Oslo" }).Name);
    }

    public class CloneAddressModule : MappingModule
    {
        public CloneAddressModule()
        {
            DefineMap<Customer, CustomerDto>().ForProperty(d => d.Note, o => o.UseValue("generated"));
            DefineMap<Address, CustomerDto>().ForProperty(d => d.Name, o => o.Skip());
            ValueTransformers.Add<long>(v => v * 10);
        }
    }

    [Fact]
    public void GeneratedCode_IsRejected_WhenRuntimeConfigurationDiffers()
    {
        // Same Customer -> CustomerDto pair as GeneratedModule, but this module adds a value transformer for long,
        // which the generated code for that pair does not apply. The engine must notice and use its compiled plan.
        var engine = new MapEngine(new CloneAddressModule());

        var info = engine.GetPlanInfo(typeof(Customer), typeof(CustomerDto));
        var dto = engine.Map<Customer, CustomerDto>(new Customer { Rating = 4 });

        Assert.NotEqual(MapPlanKind.Generated, info.Kind);
        Assert.Contains(GeneratedEnabled ? "transformer" : "disabled", info.Reason);
        Assert.Equal(40L, dto.Rating);
    }

    public abstract class Animal { public string Name { get; set; } = ""; public string Secret { get; set; } = ""; }
    public class Dog : Animal { public int Bark { get; set; } }
    public class Poodle : Dog { public int Grooming { get; set; } }
    public abstract class AnimalDto { public string Name { get; set; } = ""; public string Tag { get; set; } = ""; public string Secret { get; set; } = ""; }
    public class DogDto : AnimalDto { public int Bark { get; set; } }
    public class PoodleDto : DogDto { public int Grooming { get; set; } }

    public class IncludeModule : MappingModule
    {
        public IncludeModule()
        {
            DefineMap<Animal, AnimalDto>().Include<Dog, DogDto>().Include<Poodle, PoodleDto>()
                .ForProperty(d => d.Tag, o => o.UseValue("animal"))
                .ForProperty(d => d.Secret, o => o.Skip());
            DefineMap<Dog, DogDto>().Include<Poodle, PoodleDto>().IncludeBase<Animal, AnimalDto>();
            DefineMap<Poodle, PoodleDto>().IncludeBase<Dog, DogDto>();
        }
    }

    [Fact]
    public void IncludeBase_InheritsRules_AndMostSpecificIncludeWins()
    {
        var engine = new MapEngine(new IncludeModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(Animal), typeof(AnimalDto)).Kind);
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(Dog), typeof(DogDto)).Kind);
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(Poodle), typeof(PoodleDto)).Kind);
        var result = engine.Map<Animal, AnimalDto>(new Poodle { Name = "P", Secret = "hidden", Bark = 3, Grooming = 7 });
        var poodle = Assert.IsType<PoodleDto>(result);
        Assert.Equal("animal", poodle.Tag);
        Assert.Equal("", poodle.Secret);
        Assert.Equal(3, poodle.Bark);
        Assert.Equal(7, poodle.Grooming);
    }

    public class AllAnimal { public string Name { get; set; } = ""; public string Tag { get; set; } = ""; }
    public class AllDog : AllAnimal { public int Bark { get; set; } }
    public class AllPuppy : AllDog { public int Age { get; set; } }
    public class AllAnimalDto { public string Name { get; set; } = ""; public string Tag { get; set; } = ""; }
    public class AllDogDto : AllAnimalDto { public int Bark { get; set; } }
    public class AllPuppyDto : AllDogDto { public int Age { get; set; } }
    public class IncludeAllModule : MappingModule
    {
        public IncludeAllModule()
        {
            DefineMap<AllAnimal, AllAnimalDto>().IncludeAllDerived().ForProperty(d => d.Tag, o => o.UseValue("all"));
            DefineMap<AllDog, AllDogDto>();
            DefineMap<AllPuppy, AllPuppyDto>();
        }
    }

    [Fact]
    public void IncludeAllDerived_InheritsRules_AndDispatchesToClosestMap()
    {
        var engine = new MapEngine(new IncludeAllModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(AllAnimal), typeof(AllAnimalDto)).Kind);
        var result = Assert.IsType<AllPuppyDto>(engine.Map<AllAnimal, AllAnimalDto>(new AllPuppy { Name = "young", Bark = 2, Age = 4 }));
        Assert.Equal("all", result.Tag);
        Assert.Equal(2, result.Bark);
        Assert.Equal(4, result.Age);
    }

    public class UnsupportedBaseSource { public string Name { get; set; } = ""; }
    public class UnsupportedDerivedSource : UnsupportedBaseSource { public int Value { get; set; } }
    public abstract class UnsupportedBaseDestination { public string Name { get; set; } = ""; }
    public class UnsupportedDerivedDestination : UnsupportedBaseDestination { public int Value { get; set; } }
    public class UnsupportedBaseModule : MappingModule
    {
        public UnsupportedBaseModule()
        {
            DefineMap<UnsupportedBaseSource, UnsupportedBaseDestination>().Include<UnsupportedDerivedSource, UnsupportedDerivedDestination>().BeforeMap((s, d) => { });
            DefineMap<UnsupportedDerivedSource, UnsupportedDerivedDestination>().IncludeBase<UnsupportedBaseSource, UnsupportedBaseDestination>();
        }
    }

    [Fact]
    public void IncludeBase_UnsupportedBaseOptionsRejectGeneratedDerivedMap()
    {
        var engine = new MapEngine(new UnsupportedBaseModule());
        Assert.NotEqual(MapPlanKind.Generated, engine.GetPlanInfo(typeof(UnsupportedDerivedSource), typeof(UnsupportedDerivedDestination)).Kind);
        Assert.False(string.IsNullOrEmpty(engine.GetPlanInfo(typeof(UnsupportedDerivedSource), typeof(UnsupportedDerivedDestination)).Reason));
    }

    public class TypedDictionarySource { public Dictionary<string, int>? Values { get; set; } = new(); }
    public class TypedDictionaryDestination { public Dictionary<int, string>? Values { get; set; } = new(); }
    public class TypedDictionaryModule : MappingModule
    {
        public TypedDictionaryModule() => DefineMap<TypedDictionarySource, TypedDictionaryDestination>();
    }

    [Fact]
    public void TypedDictionaryMember_ConvertsKeysValuesAndRefillsExistingDictionary()
    {
        var engine = new MapEngine(new TypedDictionaryModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(TypedDictionarySource), typeof(TypedDictionaryDestination)).Kind);
        var source = new TypedDictionarySource { Values = new Dictionary<string, int> { ["7"] = 42 } };
        var existing = new TypedDictionaryDestination { Values = new Dictionary<int, string> { [99] = "old" } };
        var result = engine.Map<TypedDictionarySource, TypedDictionaryDestination>(source, existing);
        Assert.Same(existing, result);
        Assert.Same(existing.Values, result.Values);
        Assert.Equal(new Dictionary<int, string> { [7] = "42" }, result.Values);
    }

    public class NestedDictionaryValue { public string Text { get; set; } = ""; }
    public class NestedDictionaryValueDto { public string Text { get; set; } = ""; }
    public enum DictionaryTier { Gold, Silver }
    public class NestedDictionarySource { public Dictionary<DictionaryTier, NestedDictionaryValue> Values { get; set; } = new(); }
    public class NestedDictionaryDestination { public IDictionary<string, NestedDictionaryValueDto> Values { get; set; } = new Dictionary<string, NestedDictionaryValueDto>(); }
    public class NestedDictionaryModule : MappingModule
    {
        public NestedDictionaryModule()
        {
            DefineMap<NestedDictionaryValue, NestedDictionaryValueDto>();
            DefineMap<NestedDictionarySource, NestedDictionaryDestination>();
        }
    }

    [Fact]
    public void TypedDictionaryMember_ConvertsEnumKeyAndNestedObjectValue()
    {
        var engine = new MapEngine(new NestedDictionaryModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(NestedDictionarySource), typeof(NestedDictionaryDestination)).Kind);
        var result = engine.Map<NestedDictionarySource, NestedDictionaryDestination>(new NestedDictionarySource
        {
            Values = new Dictionary<DictionaryTier, NestedDictionaryValue> { [DictionaryTier.Gold] = new() { Text = "nested" } }
        });
        Assert.Equal("nested", result.Values["Gold"].Text);
    }

    public enum ExplicitKey { Value }
    public class ExplicitDictionarySource { public Dictionary<ExplicitKey, int> Values { get; set; } = new(); }
    public class ExplicitDictionaryDestination { public Dictionary<string, int> Values { get; set; } = new(); }
    public class ExplicitDictionaryModule : MappingModule
    {
        public ExplicitDictionaryModule()
        {
            DefineMap<ExplicitKey, string>().ConvertUsing(k => "custom");
            DefineMap<ExplicitDictionarySource, ExplicitDictionaryDestination>();
        }
    }

    [Fact]
    public void TypedDictionaryMember_FallsBackWhenExplicitKeyMapExists()
    {
        var engine = new MapEngine(new ExplicitDictionaryModule());
        Assert.NotEqual(MapPlanKind.Generated, engine.GetPlanInfo(typeof(ExplicitDictionarySource), typeof(ExplicitDictionaryDestination)).Kind);
        var mapped = engine.Map<ExplicitDictionarySource, ExplicitDictionaryDestination>(new ExplicitDictionarySource
        {
            Values = new Dictionary<ExplicitKey, int> { [ExplicitKey.Value] = 6 }
        });
        Assert.Equal(6, mapped.Values["custom"]);
    }

    public class NullDictionarySource { public Dictionary<string, int>? Values { get; set; } }
    public class NullDictionaryDestination { public Dictionary<int, string>? Values { get; set; } }
    public class NullDictionaryModule : MappingModule
    {
        public NullDictionaryModule() => DefineMap<NullDictionarySource, NullDictionaryDestination>().AllowNullCollections(true);
    }

    [Fact]
    public void TypedDictionaryMember_HonorsAllowNullCollections()
    {
        var engine = new MapEngine(new NullDictionaryModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(NullDictionarySource), typeof(NullDictionaryDestination)).Kind);
        Assert.Null(engine.Map<NullDictionarySource, NullDictionaryDestination>(new NullDictionarySource()).Values);
    }

    public class StringObjectSource { public IDictionary<string, object> Values { get; set; } = new Dictionary<string, object>(); }
    public class StringObjectDestination { public IDictionary<string, object> Values { get; set; } = new Dictionary<string, object>(); }
    public class StringObjectModule : MappingModule
    {
        public StringObjectModule() => DefineMap<StringObjectSource, StringObjectDestination>();
    }

    [Fact]
    public void StringObjectDictionaryMember_RemainsCompiled()
    {
        var engine = new MapEngine(new StringObjectModule());
        Assert.NotEqual(MapPlanKind.Generated, engine.GetPlanInfo(typeof(StringObjectSource), typeof(StringObjectDestination)).Kind);
    }

    public class KeyValueListSource { public List<KeyValuePair<string, int>> Values { get; set; } = new(); }
    public class KeyValueListDestination { public List<KeyValuePair<string, int>> Values { get; set; } = new(); }
    public class KeyValueListModule : MappingModule
    {
        public KeyValueListModule() => DefineMap<KeyValueListSource, KeyValueListDestination>();
    }

    [Fact]
    public void KeyValuePairLists_AreGeneratedAsOrdinaryCollections()
    {
        var engine = new MapEngine(new KeyValueListModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(KeyValueListSource), typeof(KeyValueListDestination)).Kind);
        var mapped = engine.Map<KeyValueListSource, KeyValueListDestination>(new KeyValueListSource
        {
            Values = new List<KeyValuePair<string, int>> { new("alpha", 1) }
        });
        Assert.Equal(new KeyValuePair<string, int>("alpha", 1), Assert.Single(mapped.Values));
    }

    public interface IAnimalDto { string Name { get; set; } }
    public class DogViewDto : IAnimalDto { public string Name { get; set; } = ""; }
    public class InterfaceBaseModule : MappingModule
    {
        public InterfaceBaseModule()
        {
            DefineMap<Animal, IAnimalDto>().Include<Dog, DogViewDto>();
            DefineMap<Dog, DogViewDto>();
        }
    }

    [Fact]
    public void InterfaceDestinationBase_IsGeneratedAndDispatchesToConcreteMap()
    {
        var engine = new MapEngine(new InterfaceBaseModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(Animal), typeof(IAnimalDto)).Kind);
        Assert.Equal("Rex", engine.Map<Animal, IAnimalDto>(new Dog { Name = "Rex" }).Name);
    }

    public class ConcreteBaseSource { public string Name { get; set; } = ""; }
    public class ConcreteDerivedSource : ConcreteBaseSource { public int Extra { get; set; } }
    public abstract class ConcreteBaseDestination { public string Name { get; set; } = ""; }
    public class ConcreteDerivedDestination : ConcreteBaseDestination { public int Extra { get; set; } }
    public class AbstractDestinationModule : MappingModule
    {
        public AbstractDestinationModule()
        {
            DefineMap<ConcreteBaseSource, ConcreteBaseDestination>().Include<ConcreteDerivedSource, ConcreteDerivedDestination>();
            DefineMap<ConcreteDerivedSource, ConcreteDerivedDestination>();
        }
    }

    [Fact]
    public void AbstractDestinationBase_IsGeneratedAndRejectsDirectConstruction()
    {
        var engine = new MapEngine(new AbstractDestinationModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(ConcreteBaseSource), typeof(ConcreteBaseDestination)).Kind);
        Assert.Throws<AutoMapSharp.Exceptions.AutoMapSharpMappingException>(() =>
            engine.Map<ConcreteBaseSource, ConcreteBaseDestination>(new ConcreteBaseSource { Name = "base" }));
    }

    public class Ticket { public int Id { get; set; } public string Title { get; set; } = ""; }
    public class TicketDto { public int Id { get; set; } public string Title { get; set; } = ""; }

    // Listed first, so the generator emits code for Ticket -> TicketDto from this plain definition.
    public class PlainTicketModule : MappingModule
    {
        public PlainTicketModule()
        {
            DefineMap<Ticket, TicketDto>();
        }
    }

    public class OrderedTicketModule : MappingModule
    {
        public OrderedTicketModule()
        {
            DefineMap<Ticket, TicketDto>().ForProperty(d => d.Title, o => o.SetMappingOrder(1));
        }
    }

    [Fact]
    public void PlainTicketMap_UsesGeneratedCode()
    {
        var engine = new MapEngine(new PlainTicketModule());

        var info = engine.GetPlanInfo(typeof(Ticket), typeof(TicketDto));

        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, info.Kind);
    }

    [Fact]
    public void GeneratedCode_IsRejected_WhenRuntimeConfigurationSetsMappingOrder()
    {
        // The generated code for Ticket -> TicketDto comes from PlainTicketModule and maps members in declaration order.
        // OrderedTicketModule sets SetMappingOrder on the same pair, so the engine must use its own plan instead.
        var engine = new MapEngine(new OrderedTicketModule());

        var info = engine.GetPlanInfo(typeof(Ticket), typeof(TicketDto));
        var dto = engine.Map<Ticket, TicketDto>(new Ticket { Id = 3, Title = "Bug" });

        Assert.NotEqual(MapPlanKind.Generated, info.Kind);
        Assert.Contains(GeneratedEnabled ? "configured differently" : "disabled", info.Reason);
        Assert.Equal(3, dto.Id);
        Assert.Equal("Bug", dto.Title);
    }
}
