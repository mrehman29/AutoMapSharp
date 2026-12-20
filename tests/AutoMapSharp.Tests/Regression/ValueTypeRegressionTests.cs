using System;
using AutoMapSharp.Exceptions;
using Xunit;

namespace AutoMapSharp.Tests.Regression;

public class ValueTypeRegressionTests
{
    public enum Level { Low, High }

    public class NullableSource
    {
        public int? Int { get; set; }
        public long? Long { get; set; }
        public decimal? Decimal { get; set; }
        public double? Double { get; set; }
        public bool? Bool { get; set; }
        public Guid? Guid { get; set; }
        public DateTime? DateTime { get; set; }
        public DateTimeOffset? DateTimeOffset { get; set; }
        public Level? Level { get; set; }
    }

    public class NullableDestination
    {
        public int? Int { get; set; }
        public long? Long { get; set; }
        public decimal? Decimal { get; set; }
        public double? Double { get; set; }
        public bool? Bool { get; set; }
        public Guid? Guid { get; set; }
        public DateTime? DateTime { get; set; }
        public DateTimeOffset? DateTimeOffset { get; set; }
        public Level? Level { get; set; }
    }

    public class IntSource { public int Value { get; set; } }
    public class NullableIntSource { public int? Value { get; set; } }
    public class IntDestination { public int Value { get; set; } }
    public class NullableIntDestination { public int? Value { get; set; } }
    public class IntWithFallbackDestination { public int Value { get; set; } }

    public readonly struct Money
    {
        public Money(decimal amount, string currency) { Amount = amount; Currency = currency; }
        public decimal Amount { get; }
        public string Currency { get; }
    }

    public record struct Point(int X, int Y);

    public class StructSource
    {
        public TimeSpan Duration { get; set; }
        public DateOnly Day { get; set; }
        public TimeOnly Time { get; set; }
        public Money Price { get; set; }
        public Point Location { get; set; }
    }

    public class StructDestination
    {
        public TimeSpan Duration { get; set; }
        public DateOnly Day { get; set; }
        public TimeOnly Time { get; set; }
        public Money Price { get; set; }
        public Point Location { get; set; }
    }

    public class ObjectHolder { public object? Payload { get; set; } }
    public class ObjectHolderDto { public object? Payload { get; set; } }

    public class Address { public string City { get; set; } = ""; }
    public class Customer { public Address? Address { get; set; } }
    public class CustomerDto { public Address? Address { get; set; } }

    // DTOs for Issue #76 (UseValue(null) on value-type members).
    public class CountSrc { public int Count { get; set; } }
    public class CountDto { public int Count { get; set; } }

    public class MixedSrc { public int Count { get; set; } public string? Name { get; set; } public int? OptCount { get; set; } }
    public class MixedDto { public int Count { get; set; } public string? Name { get; set; } public int? OptCount { get; set; } }

    public class LevelSrc { public Level Level { get; set; } }
    public class LevelDto { public Level Level { get; set; } }

    public class OuterSrc { public InnerDto Inner { get; set; } = new(); }
    public class OuterDto { public InnerDto Inner { get; set; } = new(); }
    public class InnerDto { public int Count { get; set; } public string? Name { get; set; } }

    public class Box<T> { public T Value { get; set; } = default!; }
    public class BoxDto<T> { public T Value { get; set; } = default!; }

    public class StructBox<T> where T : struct { public T Value { get; set; } }
    public class StructBoxDto<T> where T : struct { public T Value { get; set; } }

    // Destination with two reference-type members that differ only in case. A typed
    // ForProperty(d => d.Name, ...) selects the exact member, so null-constant validation must not
    // re-resolve the name with IgnoreCase and throw AmbiguousMatchException.
    public class DupCaseSource { public string? Name { get; set; } }
    public class DupCaseDto { public string? Name { get; set; } public string? name { get; set; } }

    public class ValueTypeModule : MappingModule
    {
        public ValueTypeModule()
        {
            DefineMap<NullableSource, NullableDestination>();
            DefineMap<IntSource, NullableIntDestination>();
            DefineMap<NullableIntSource, IntDestination>();
            DefineMap<NullableIntSource, IntWithFallbackDestination>()
                .ForProperty(d => d.Value, o => o.Fallback(5));
            DefineMap<StructSource, StructDestination>();
            DefineMap<ObjectHolder, ObjectHolderDto>();
            DefineMap<Customer, CustomerDto>();
        }
    }

    public class CloneModule : MappingModule
    {
        public CloneModule()
        {
            DefineMap<Customer, CustomerDto>();
            DefineMap<Address, Address>();
        }
    }

    private static readonly IMapEngine Engine = new MapEngine(new ValueTypeModule());

    [Fact]
    [Trait("Finding", "F01")]
    public void F01_NullableValueTypes_WithValues_ArePreserved()
    {
        var source = new NullableSource
        {
            Int = 42,
            Long = 9_000_000_000L,
            Decimal = 19.95m,
            Double = 3.25,
            Bool = true,
            Guid = new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"),
            DateTime = new DateTime(2024, 5, 6, 7, 8, 9),
            DateTimeOffset = new DateTimeOffset(2024, 5, 6, 7, 8, 9, TimeSpan.FromHours(2)),
            Level = Level.High
        };

        var result = Engine.Map<NullableSource, NullableDestination>(source);

        Assert.Equal(source.Int, result.Int);
        Assert.Equal(source.Long, result.Long);
        Assert.Equal(source.Decimal, result.Decimal);
        Assert.Equal(source.Double, result.Double);
        Assert.Equal(source.Bool, result.Bool);
        Assert.Equal(source.Guid, result.Guid);
        Assert.Equal(source.DateTime, result.DateTime);
        Assert.Equal(source.DateTimeOffset, result.DateTimeOffset);
        Assert.Equal(source.Level, result.Level);
    }

    [Fact]
    [Trait("Finding", "F01")]
    public void F01_NullableValueTypes_WithNulls_StayNull()
    {
        var result = Engine.Map<NullableSource, NullableDestination>(new NullableSource());

        Assert.Null(result.Int);
        Assert.Null(result.Long);
        Assert.Null(result.Decimal);
        Assert.Null(result.Double);
        Assert.Null(result.Bool);
        Assert.Null(result.Guid);
        Assert.Null(result.DateTime);
        Assert.Null(result.DateTimeOffset);
        Assert.Null(result.Level);
    }

    [Fact]
    [Trait("Finding", "F01")]
    public void F01_IntToNullableInt_PreservesValue()
    {
        var result = Engine.Map<IntSource, NullableIntDestination>(new IntSource { Value = 42 });
        Assert.Equal(42, result.Value);
    }

    [Fact]
    [Trait("Finding", "F01")]
    public void F01_NullableIntToInt_PreservesValue()
    {
        var result = Engine.Map<NullableIntSource, IntDestination>(new NullableIntSource { Value = 42 });
        Assert.Equal(42, result.Value);
    }

    [Fact]
    [Trait("Finding", "F01")]
    public void F01_NullToInt_WithoutFallback_IsZero()
    {
        var result = Engine.Map<NullableIntSource, IntDestination>(new NullableIntSource { Value = null });
        Assert.Equal(0, result.Value);
    }

    [Fact]
    [Trait("Finding", "F01")]
    public void F01_NullToInt_WithFallback_UsesFallback()
    {
        var result = Engine.Map<NullableIntSource, IntWithFallbackDestination>(new NullableIntSource { Value = null });
        Assert.Equal(5, result.Value);
    }

    [Fact]
    [Trait("Finding", "F02")]
    public void F02_StructProperties_ArePreserved()
    {
        var source = new StructSource
        {
            Duration = TimeSpan.FromMinutes(90),
            Day = new DateOnly(2024, 5, 6),
            Time = new TimeOnly(13, 45, 10),
            Price = new Money(12.5m, "EUR"),
            Location = new Point(3, 4)
        };

        var result = Engine.Map<StructSource, StructDestination>(source);

        Assert.Equal(source.Duration, result.Duration);
        Assert.Equal(source.Day, result.Day);
        Assert.Equal(source.Time, result.Time);
        Assert.Equal(12.5m, result.Price.Amount);
        Assert.Equal("EUR", result.Price.Currency);
        Assert.Equal(source.Location, result.Location);
    }

    public static TheoryData<object> ObjectPayloads() => new()
    {
        "hello",
        42,
        new Address { City = "Oslo" }
    };

    [Theory]
    [MemberData(nameof(ObjectPayloads))]
    [Trait("Finding", "F07")]
    public void F07_ObjectProperty_KeepsSameInstance(object payload)
    {
        var result = Engine.Map<ObjectHolder, ObjectHolderDto>(new ObjectHolder { Payload = payload });
        Assert.Same(payload, result.Payload);
    }

    [Fact]
    [Trait("Finding", "F18")]
    public void F18_SameTypeNestedObject_WithoutMap_AssignsReference()
    {
        var address = new Address { City = "Oslo" };
        var result = Engine.Map<Customer, CustomerDto>(new Customer { Address = address });
        Assert.Same(address, result.Address);
    }

    [Fact]
    [Trait("Finding", "F18")]
    public void F18_SameTypeNestedObject_WithExplicitMap_CreatesNewInstance()
    {
        var engine = new MapEngine(new CloneModule());
        var address = new Address { City = "Oslo" };

        var result = engine.Map<Customer, CustomerDto>(new Customer { Address = address });

        Assert.NotNull(result.Address);
        Assert.NotSame(address, result.Address);
        Assert.Equal("Oslo", result.Address!.City);
    }

    // Issue #76: UseValue(null) on a non-nullable value-type member is rejected at configuration/freeze/closure time.

    private sealed class IntUseValueModule : MappingModule
    {
        public IntUseValueModule()
        {
            DefineMap(typeof(CountSrc), typeof(CountDto))
                .ForProperty("Count", o => o.UseValue(null));
        }
    }

    private sealed class NullableIntUseValueModule : MappingModule
    {
        public NullableIntUseValueModule()
        {
            DefineMap(typeof(NullableIntSource), typeof(NullableIntDestination))
                .ForProperty("Value", o => o.UseValue(null));
        }
    }

    private sealed class StringUseValueModule : MappingModule
    {
        public StringUseValueModule()
        {
            DefineMap(typeof(MixedSrc), typeof(MixedDto))
                .ForProperty("Name", o => o.UseValue(null));
        }
    }

    private sealed class LevelUseValueModule : MappingModule
    {
        public LevelUseValueModule()
        {
            DefineMap(typeof(LevelSrc), typeof(LevelDto))
                .ForProperty("Level", o => o.UseValue(null));
        }
    }

    private sealed class StructUseValueModule : MappingModule
    {
        public StructUseValueModule()
        {
            DefineMap(typeof(StructSource), typeof(StructDestination))
                .ForProperty("Price", o => o.UseValue(null));
        }
    }

    private sealed class ForPathUseValueModule : MappingModule
    {
        public ForPathUseValueModule()
        {
            DefineMap<OuterSrc, OuterDto>()
                .ForPath(d => (object?)d.Inner.Count, o => o.UseValue(null));
        }
    }

    private sealed class BoxUseValueModule : MappingModule
    {
        public BoxUseValueModule()
        {
            DefineMap(typeof(Box<>), typeof(BoxDto<>))
                .ForProperty("Value", o => o.UseValue(null));
        }
    }

    private sealed class BoxStringTemplateModule : MappingModule
    {
        public BoxStringTemplateModule()
        {
            DefineMap(typeof(Box<>), typeof(BoxDto<>))
                .ForProperty("Value", o => o.UseValue("x"));
        }
    }

    private sealed class StructBoxUseValueModule : MappingModule
    {
        public StructBoxUseValueModule()
        {
            DefineMap(typeof(StructBox<>), typeof(StructBoxDto<>))
                .ForProperty("Value", o => o.UseValue(null));
        }
    }

    private sealed class DupCaseUseValueModule : MappingModule
    {
        public DupCaseUseValueModule()
        {
            DefineMap<DupCaseSource, DupCaseDto>()
                .ForProperty(d => d.Name, o => o.UseValue(null));
        }
    }

    [Fact]
    public void UseValue_Null_On_Int_Member_Throws_AtConfiguration()
    {
        var ex = Assert.Throws<AutoMapSharpConfigurationException>(() => new IntUseValueModule());
        Assert.Contains("Count", ex.Message);
        Assert.Contains("System.Int32", ex.Message);
    }

    [Fact]
    public void UseValue_Null_Under_Global_ForAllMaps_ForProperty_Route_Throws()
    {
        var ex = Assert.Throws<AutoMapSharpConfigurationException>(() => new MapEngine(cfg =>
        {
            cfg.DefineMap<CountSrc, CountDto>();
            cfg.ForAllMaps((_, def) => def.ForProperty("Count", o => o.UseValue(null)));
        }));
        Assert.Contains("Count", ex.Message);
        Assert.Contains("System.Int32", ex.Message);
    }

    [Fact]
    public void UseValue_Null_Under_Global_ForAllPropertyMaps_Throws()
    {
        var ex = Assert.Throws<AutoMapSharpConfigurationException>(() => new MapEngine(cfg =>
        {
            cfg.DefineMap<MixedSrc, MixedDto>();
            cfg.ForAllPropertyMaps(_ => true, (_, o) => o.UseValue(null));
        }));
        Assert.Contains("Count", ex.Message);
        Assert.Contains("System.Int32", ex.Message);
    }

    [Fact]
    public void UseValue_Null_On_NullableInt_Member_MapsToNull()
    {
        var engine = new MapEngine(new NullableIntUseValueModule());
        var result = engine.Map<NullableIntSource, NullableIntDestination>(new NullableIntSource { Value = 5 });
        Assert.Null(result.Value);
    }

    [Fact]
    public void UseValue_Null_On_String_Member_MapsToNull()
    {
        var engine = new MapEngine(new StringUseValueModule());
        var result = engine.Map<MixedSrc, MixedDto>(new MixedSrc { Name = "Alice" });
        Assert.Null(result.Name);
    }

    [Fact]
    public void UseValue_Null_On_Enum_Member_Throws()
    {
        var ex = Assert.Throws<AutoMapSharpConfigurationException>(() => new LevelUseValueModule());
        Assert.Contains("Level", ex.Message);
        Assert.Contains(typeof(Level).FullName!, ex.Message);
    }

    [Fact]
    public void UseValue_Null_On_Struct_Member_Throws()
    {
        var ex = Assert.Throws<AutoMapSharpConfigurationException>(() => new StructUseValueModule());
        Assert.Contains("Price", ex.Message);
        Assert.Contains(typeof(Money).FullName!, ex.Message);
    }

    [Fact]
    public void UseValue_Null_On_ForPath_NestedValueType_Leaf_Throws()
    {
        var ex = Assert.Throws<AutoMapSharpConfigurationException>(() => new ForPathUseValueModule());
        Assert.Contains("Count", ex.Message);
        Assert.Contains("System.Int32", ex.Message);
    }

    [Fact]
    public void UseValue_Null_On_OpenGeneric_Template_ValueTypeClosure_Throws()
    {
        var engine = new MapEngine(new BoxUseValueModule());
        var ex = Assert.Throws<AutoMapSharpConfigurationException>(
            () => engine.Map<Box<int>, BoxDto<int>>(new Box<int> { Value = 1 }));
        Assert.Contains("Value", ex.Message);
        Assert.Contains("System.Int32", ex.Message);
    }

    [Fact]
    public void UseValue_Null_On_OpenGeneric_Template_ReferenceClosure_Allowed()
    {
        var engine = new MapEngine(new BoxUseValueModule());
        var result = engine.Map<Box<string>, BoxDto<string>>(new Box<string> { Value = "hello" });
        Assert.Null(result.Value);
    }

    [Fact]
    public void UseValue_Null_Hook_On_ClosedGeneric_Map_WithExistingTemplateRule_Throws()
    {
        var ex = Assert.Throws<AutoMapSharpConfigurationException>(() => new MapEngine(cfg =>
        {
            cfg.AddModule(new BoxStringTemplateModule());
            cfg.ForAllPropertyMaps(_ => true, (_, o) => o.UseValue(null));
        }).Map<Box<int>, BoxDto<int>>(new Box<int> { Value = 1 }));
        Assert.Contains("Value", ex.Message);
        Assert.Contains("System.Int32", ex.Message);
    }

    [Fact]
    public void UseValue_Null_On_StructConstrained_OpenGeneric_Template_ThrowsAtDefinition()
    {
        // A `where T : struct` generic parameter is a value type, so the guard rejects it when the module is built,
        // before any closure. The message names the open generic parameter via FullName ?? Name (plan §1).
        var ex = Assert.Throws<AutoMapSharpConfigurationException>(() => new StructBoxUseValueModule());
        string typeParam = typeof(StructBox<>).GetGenericArguments()[0].Name; // "T"
        Assert.Contains("Value", ex.Message);
        Assert.Contains($"({typeParam})", ex.Message);
    }

    [Fact]
    public void UseValue_Null_On_Typed_ForProperty_With_DuplicateCaseName_DoesNotThrow()
    {
        // Both destination members are reference types (string?), so UseValue(null) is valid for either case.
        // Null-constant validation must use the exact member the typed ForProperty selected instead of an
        // IgnoreCase re-lookup, which would throw AmbiguousMatchException for Name/name.
        var engine = new MapEngine(new DupCaseUseValueModule());
        var result = engine.Map<DupCaseSource, DupCaseDto>(new DupCaseSource { Name = "Alice" });
        Assert.Null(result.Name);
    }
}
