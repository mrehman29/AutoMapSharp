using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using AutoMapSharp.Generated;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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

    /// <summary>
    /// Runs the source generator over a code snippet and returns its diagnostics and the generated source ("" when no file is emitted).
    /// </summary>
    private static (ImmutableArray<Diagnostic> Diagnostics, string Generated) RunGenerator(string code)
    {
        var references = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Dictionary<,>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(MappingModule).Assembly.Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location)
        };
        var compilation = CSharpCompilation.Create("GeneratorTest", new[] { CSharpSyntaxTree.ParseText(code) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new AutoMapSharp.Generators.AutoMapSharpGenerator());
        var result = driver.RunGenerators(compilation).GetRunResult();
        var generated = string.Concat(result.GeneratedTrees.Select(t => t.GetText().ToString()));
        return (result.Diagnostics, generated);
    }

    [Fact]
    public void RunGenerator_EmitsPlainMap()
    {
        const string code = @"
using AutoMapSharp;
public class P { public string Name { get; set; } = """"; }
public class PDto { public string Name { get; set; } = """"; }
public class M : MappingModule { public M() { DefineMap<P, PDto>(); } }";
        var (diagnostics, generated) = RunGenerator(code);
        Assert.Contains("GeneratedMap<global::P, global::PDto>", generated);
        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS100");
    }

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
        var info = engine.GetPlanInfo(typeof(UnsupportedDerivedSource), typeof(UnsupportedDerivedDestination));
        Assert.NotEqual(MapPlanKind.Generated, info.Kind);
        Assert.Contains(GeneratedEnabled ? "did not emit" : "disabled", info.Reason);
    }

    [Fact]
    public void IncludeBase_UnsupportedBase_Ams100NamesInheritedBaseMap()
    {
        const string code = @"
using AutoMapSharp;
public class B { public string Name { get; set; } = """"; }
public class D : B { public int Value { get; set; } }
public class D2 : B { }
public abstract class BDto { public string Name { get; set; } = """"; }
public class DDto : BDto { public int Value { get; set; } }
public class D2Dto : BDto { }
public class M : MappingModule { public M() {
    DefineMap<B, BDto>().Include<D, DDto>().BeforeMap((s, d) => { });
    DefineMap<D, DDto>().IncludeBase<B, BDto>();
    DefineMap<D2, D2Dto>().IncludeBase<B, BDto>(); } }";
        var (diagnostics, generated) = RunGenerator(code);
        foreach (var pair in new[] { "'D' to 'DDto'", "'D2' to 'D2Dto'" })
        {
            var diagnostic = Assert.Single(diagnostics, d => d.Id == "AMS100" && d.GetMessage().Contains(pair));
            Assert.Contains("inherited base map B -> BDto is not generatable (it uses BeforeMap)", diagnostic.GetMessage());
        }
        Assert.DoesNotContain("GeneratedMap<global::D2, global::D2Dto>", generated); // a failed base is never memoized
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
        var originalValues = existing.Values;
        var result = engine.Map<TypedDictionarySource, TypedDictionaryDestination>(source, existing);
        Assert.Same(existing, result);
        Assert.Same(originalValues, result.Values);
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

#pragma warning disable CS8714 // Dictionary<int?, ...> is valid at run time; the notnull annotation is only advisory.
    public class NullableKeyDictionarySource { public Dictionary<string, int> Values { get; set; } = new(); }
    public class NullableKeyDictionaryDestination { public Dictionary<int?, int> Values { get; set; } = new(); }
    public class NullableKeyDictionaryModule : MappingModule
    {
        public NullableKeyDictionaryModule() => DefineMap<NullableKeyDictionarySource, NullableKeyDictionaryDestination>();
    }

    [Fact]
    public void TypedDictionaryMember_NullableValueTypeKeyFallsBackToCompiledPlan()
    {
        var engine = new MapEngine(new NullableKeyDictionaryModule());
        var info = engine.GetPlanInfo(typeof(NullableKeyDictionarySource), typeof(NullableKeyDictionaryDestination));
        Assert.NotEqual(MapPlanKind.Generated, info.Kind);
        Assert.Contains(GeneratedEnabled ? "did not emit" : "disabled", info.Reason);
        var mapped = engine.Map<NullableKeyDictionarySource, NullableKeyDictionaryDestination>(
            new NullableKeyDictionarySource { Values = new Dictionary<string, int> { ["7"] = 42 } });
        Assert.Equal(42, mapped.Values[7]);
    }
#pragma warning restore CS8714

    [Fact]
    public void TypedDictionaryMember_NullableValueTypeKey_Ams100Reason()
    {
        const string code = @"
#pragma warning disable CS8714
using System.Collections.Generic;
using AutoMapSharp;
public class S { public Dictionary<string, int> Values { get; set; } = new(); }
public class D { public Dictionary<int?, int> Values { get; set; } = new(); }
public class M : MappingModule { public M() { DefineMap<S, D>(); } }";
        var (diagnostics, generated) = RunGenerator(code);
        Assert.Contains(diagnostics, d => d.Id == "AMS100" && d.GetMessage().Contains("'S' to 'D'") &&
                                          d.GetMessage().Contains("nullable value type dictionary key"));
        Assert.DoesNotContain("GeneratedMap<global::S, global::D>", generated);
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

    // Not named by any Include: only the runtime type of an existing destination object.
    public class OtherConcreteDestination : ConcreteBaseDestination { }

    [Fact]
    public void AbstractDestinationBase_WithInclude_MapsIntoExistingDestination()
    {
        var engine = new MapEngine(new AbstractDestinationModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(ConcreteBaseSource), typeof(ConcreteBaseDestination)).Kind);
        var existing = new OtherConcreteDestination();
        var result = engine.Map<ConcreteBaseSource, ConcreteBaseDestination>(new ConcreteBaseSource { Name = "base" }, existing);
        Assert.Same(existing, result);
        Assert.Equal("base", existing.Name);
    }

    public class OtherAnimalView : IAnimalDto { public string Name { get; set; } = ""; }

    [Fact]
    public void InterfaceDestinationBase_WithInclude_MapsIntoExistingDestination()
    {
        var engine = new MapEngine(new InterfaceBaseModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(Animal), typeof(IAnimalDto)).Kind);
        var existing = new OtherAnimalView();
        var result = engine.Map<Animal, IAnimalDto>(new Dog { Name = "Rex" }, existing);
        Assert.Same(existing, result);
        Assert.Equal("Rex", existing.Name);
    }

    public abstract class NoIncludeAbstractDestination { public string Name { get; set; } = ""; }
    public class NoIncludeConcrete : NoIncludeAbstractDestination { }
    public class NoIncludeAbstractModule : MappingModule
    {
        public NoIncludeAbstractModule() => DefineMap<ConcreteBaseSource, NoIncludeAbstractDestination>();
    }

    [Fact]
    public void AbstractDestinationWithoutInclude_IsNotGenerated()
    {
        var engine = new MapEngine(new NoIncludeAbstractModule());
        var info = engine.GetPlanInfo(typeof(ConcreteBaseSource), typeof(NoIncludeAbstractDestination));
        Assert.NotEqual(MapPlanKind.Generated, info.Kind);
        Assert.Contains(GeneratedEnabled ? "did not emit" : "disabled", info.Reason);
        var existing = new NoIncludeConcrete();
        var result = engine.Map<ConcreteBaseSource, NoIncludeAbstractDestination>(new ConcreteBaseSource { Name = "kept" }, existing);
        Assert.Same(existing, result);
        Assert.Equal("kept", existing.Name);

        const string code = @"
using AutoMapSharp;
public class S { public string Name { get; set; } = """"; }
public abstract class NoIncludeDto { public string Name { get; set; } = """"; }
public class M : MappingModule { public M() { DefineMap<S, NoIncludeDto>(); } }";
        var (diagnostics, _) = RunGenerator(code);
        Assert.Contains(diagnostics, d => d.Id == "AMS100" && d.GetMessage().Contains("'S' to 'NoIncludeDto'") &&
                                          d.GetMessage().Contains("abstract without Include or IncludeAllDerived"));
    }

    public class RevBase { public string Name { get; set; } = ""; public string Code { get; set; } = ""; }
    public class RevDerived : RevBase { public int Extra { get; set; } }
    public class RevBaseDto { public string Name { get; set; } = ""; public string Code { get; set; } = ""; }
    public class RevDerivedDto : RevBaseDto { public int Extra { get; set; } }
    public class ReverseIncludeAllModule : MappingModule
    {
        public ReverseIncludeAllModule()
        {
            DefineMap<RevBase, RevBaseDto>().ForProperty(d => d.Code, o => o.Skip()).ReverseMap().IncludeAllDerived();
            DefineMap<RevDerived, RevDerivedDto>();
        }
    }

    [Fact]
    public void ReverseMapIncludeAllDerived_DoesNotLeakOntoForwardMap()
    {
        var engine = new MapEngine(new ReverseIncludeAllModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(RevDerived), typeof(RevDerivedDto)).Kind);
        Assert.Equal("c", engine.Map<RevDerived, RevDerivedDto>(new RevDerived { Code = "c" }).Code);
    }

    [Fact]
    public void ReverseMapIncludeAllDerived_DoesNotLeakOntoForwardMap_Generator()
    {
        const string code = @"
using AutoMapSharp;
public class RevBase { public string Name { get; set; } = """"; public string Code { get; set; } = """"; }
public class RevDerived : RevBase { public int Extra { get; set; } }
public class RevBaseDto { public string Name { get; set; } = """"; public string Code { get; set; } = """"; }
public class RevDerivedDto : RevBaseDto { public int Extra { get; set; } }
public class M : MappingModule { public M() {
    DefineMap<RevBase, RevBaseDto>().ForProperty(d => d.Code, o => o.Skip()).ReverseMap().IncludeAllDerived();
    DefineMap<RevDerived, RevDerivedDto>(); } }";
        var (diagnostics, generated) = RunGenerator(code);
        var lines = generated.Split('\n');
        var forward = Assert.Single(lines, l => l.Contains("GeneratedMap<global::RevBase, global::RevBaseDto>"));
        Assert.Contains("Code!skip", forward); // sanity: the forward map's own skip is emitted
        var registration = Assert.Single(lines, l => l.Contains("GeneratedMap<global::RevDerived, global::RevDerivedDto>"));
        Assert.Contains("\"Code=>Code\"", registration);
        Assert.DoesNotContain("Code!skip", registration);
        Assert.DoesNotContain(diagnostics, d => d.Id == "AMS100" && d.GetMessage().Contains("'RevDerived' to 'RevDerivedDto'"));
    }

    public class RevSource { public string Name { get; set; } = ""; }
    public class RevSourceDerived : RevSource { }
    public abstract class RevAbstractDto { public string Name { get; set; } = ""; }
    public class RevConcreteDto : RevAbstractDto { }
    public class ReverseIncludeModule : MappingModule
    {
        public ReverseIncludeModule() => DefineMap<RevSource, RevAbstractDto>().ReverseMap().Include<RevConcreteDto, RevSourceDerived>();
    }

    [Fact]
    public void ReverseMapInclude_DoesNotMakeAbstractForwardMapGeneratable()
    {
        var engine = new MapEngine(new ReverseIncludeModule());
        var info = engine.GetPlanInfo(typeof(RevSource), typeof(RevAbstractDto));
        Assert.NotEqual(MapPlanKind.Generated, info.Kind);
        Assert.Contains(GeneratedEnabled ? "did not emit" : "disabled", info.Reason);
    }

    [Fact]
    public void ReverseMapInclude_DoesNotMakeAbstractForwardMapGeneratable_Generator()
    {
        const string code = @"
using AutoMapSharp;
public class RevSource { public string Name { get; set; } = """"; }
public class RevSourceDerived : RevSource { }
public abstract class RevAbstractDto { public string Name { get; set; } = """"; }
public class RevConcreteDto : RevAbstractDto { }
public class M : MappingModule { public M() {
    DefineMap<RevSource, RevAbstractDto>().ReverseMap().Include<RevConcreteDto, RevSourceDerived>(); } }";
        var (diagnostics, generated) = RunGenerator(code);
        Assert.DoesNotContain("GeneratedMap<global::RevSource, global::RevAbstractDto>", generated);
        Assert.Single(diagnostics, d => d.Id == "AMS100" && d.GetMessage().Contains("'RevSource' to 'RevAbstractDto'") &&
                                        d.GetMessage().Contains("abstract without Include or IncludeAllDerived"));
    }

    public class PrecBase { public string Name { get; set; } = ""; }
    public class PrecMid : PrecBase { }
    public class PrecLeaf : PrecMid { }
    public class PrecBaseDto { public string Name { get; set; } = ""; public string Note { get; set; } = ""; }
    public class PrecMidDto : PrecBaseDto { }
    public class PrecLeafDto : PrecMidDto { }
    public class PrecedenceModule : MappingModule
    {
        public PrecedenceModule()
        {
            DefineMap<PrecBase, PrecBaseDto>().IncludeAllDerived().ForProperty(d => d.Note, o => o.UseValue("all"));
            DefineMap<PrecMid, PrecMidDto>().ForProperty(d => d.Note, o => o.Skip());
            DefineMap<PrecLeaf, PrecLeafDto>().IncludeBase<PrecMid, PrecMidDto>();
        }
    }

    [Fact]
    public void IncludeBase_ExplicitBaseThenIncludeAllDerivedBase_OwnRulesWin()
    {
        var engine = new MapEngine(new PrecedenceModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(PrecLeaf), typeof(PrecLeafDto)).Kind);
        Assert.Equal("all", engine.Map<PrecLeaf, PrecLeafDto>(new PrecLeaf { Name = "leaf" }).Note);
    }

    public interface IStructSrc { string Name { get; } string Note { get; } }
    public struct StructSrc : IStructSrc { public string Name { get; set; } public string Note { get; set; } }
    public class StructDto { public string Name { get; set; } = ""; public string Note { get; set; } = ""; }
    public class StructIncludeAllModule : MappingModule
    {
        public StructIncludeAllModule()
        {
            DefineMap<IStructSrc, StructDto>().IncludeAllDerived().ForProperty(d => d.Note, o => o.Skip());
            DefineMap<StructSrc, StructDto>();
        }
    }

    [Fact]
    public void IncludeAllDerived_StructSourceInheritsInterfaceBaseRules()
    {
        var engine = new MapEngine(new StructIncludeAllModule());
        Assert.Equal(GeneratedEnabled ? MapPlanKind.Generated : MapPlanKind.Compiled, engine.GetPlanInfo(typeof(StructSrc), typeof(StructDto)).Kind);
        var result = engine.Map<StructSrc, StructDto>(new StructSrc { Name = "n", Note = "ignored" });
        Assert.Equal("n", result.Name);
        Assert.Equal("", result.Note);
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
