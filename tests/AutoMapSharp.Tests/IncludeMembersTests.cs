using System;
using System.Linq;
using AutoMapSharp.Configuration;
using AutoMapSharp.Exceptions;
using AutoMapSharp.Generated;
using Xunit;

namespace AutoMapSharp.Tests;

/// <summary>
/// IncludeMembers: members of child objects on the source are inlined onto the destination by convention.
/// The suite runs in the default (generated), interpreted and compiled modes.
/// </summary>
public class IncludeMembersTests
{
    private static bool GeneratedEnabled =>
        !string.Equals(Environment.GetEnvironmentVariable("AUTOMAPSHARP_DISABLE_GENERATED"), "1", StringComparison.Ordinal);

    // Basic: properties and fields of one child.
    public class Profile { public string Email { get; set; } = ""; public int Age { get; set; } public string Nickname = ""; }
    public class Account { public int Id { get; set; } public Profile? Profile { get; set; } }
    public class AccountDto { public int Id { get; set; } public string? Email { get; set; } public int Age { get; set; } public string? Nickname { get; set; } }

    // Multiple children, collisions and precedence.
    public class First { public string Name { get; set; } = ""; public string Shared { get; set; } = ""; }
    public class Second { public string Shared { get; set; } = ""; public string Extra { get; set; } = ""; }
    public class Composite { public string Title { get; set; } = ""; public string Name { get; set; } = ""; public First? First { get; set; } public Second? Second { get; set; } }
    public class CompositeDto { public string? Title { get; set; } public string? Name { get; set; } public string? Shared { get; set; } public string? Extra { get; set; } }
    public class CompositeChainedDto { public string? Title { get; set; } public string? Shared { get; set; } public string? Extra { get; set; } }

    // Nested chains and flattening within a child.
    public class Address { public string City { get; set; } = ""; }
    public class GrandChild { public string Code { get; set; } = ""; public Address? Address { get; set; } }
    public class Child { public GrandChild? GrandChild { get; set; } }
    public class Root { public Child? Child { get; set; } }
    public class RootDto { public string? Code { get; set; } public string? AddressCity { get; set; } }

    // Struct child.
    public struct Point { public int X { get; set; } public int Y { get; set; } }
    public class Shape { public Point Origin { get; set; } }
    public class ShapeDto { public int X { get; set; } public int Y { get; set; } }

    // ForProperty overrides.
    public class Order { public Profile? Profile { get; set; } }
    public class OrderDto { public string? Email { get; set; } public int Age { get; set; } public string? Nickname { get; set; } }

    // Constructor / record destinations.
    public record AccountRecord(int Id, string? Email, int Age);

    // Validation.
    public class SourceValidated { public Profile Profile { get; set; } = new(); }
    public class SourceValidatedDto { public string? Email { get; set; } public int Age { get; set; } public string? Nickname { get; set; } }
    public class Unmatched { public Profile? Profile { get; set; } }
    public class UnmatchedDto { public string? Email { get; set; } public string? Missing { get; set; } }

    // IncludeBase.
    public class BaseSource { public First? First { get; set; } }
    public class DerivedSource : BaseSource { public Second? Second { get; set; } }
    public class BaseDest { public string? Shared { get; set; } }
    public class DerivedDest : BaseDest { public string? Name { get; set; } public string? Extra { get; set; } }

    // Projection.
    public class ProjectionSource { public int Id { get; set; } public Profile Profile { get; set; } = new(); }
    public class ProjectionDto { public int Id { get; set; } public string? Email { get; set; } public int Age { get; set; } }

    public class BasicModule : MappingModule
    {
        public BasicModule()
        {
            DefineMap<Account, AccountDto>().IncludeMembers(s => s.Profile);
            DefineMap<Composite, CompositeDto>().IncludeMembers(s => s.First, s => s.Second);
            DefineMap<Composite, CompositeChainedDto>().IncludeMembers(s => s.Second).IncludeMembers(s => s.First);
            DefineMap<Root, RootDto>().IncludeMembers(s => s.Child!.GrandChild);
            DefineMap<Shape, ShapeDto>().IncludeMembers(s => s.Origin);
            DefineMap<Account, AccountRecord>().IncludeMembers(s => s.Profile);
            DefineMap<ProjectionSource, ProjectionDto>().IncludeMembers(s => s.Profile);
        }
    }

    public class OverrideModule : MappingModule
    {
        public OverrideModule()
        {
            DefineMap<Order, OrderDto>()
                .IncludeMembers(s => s.Profile)
                .ForProperty(d => d.Email, o => o.MapSource(s => "override"))
                .ForProperty(d => d.Age, o => o.UseValue(99))
                .ForProperty(d => d.Nickname, o => o.Skip());
        }
    }

    public class FallbackModule : MappingModule
    {
        public FallbackModule()
        {
            DefineMap<Order, OrderDto>()
                .IncludeMembers(s => s.Profile)
                .ForProperty(d => d.Email, o => o.Fallback("none"));
        }
    }

    public class ValidationModule : MappingModule
    {
        public ValidationModule()
        {
            DefineMap<Account, AccountDto>().IncludeMembers(s => s.Profile);
            DefineMap<SourceValidated, SourceValidatedDto>().IncludeMembers(s => s.Profile).ValidateMembers(MemberList.Source);
        }
    }

    public class UnmatchedModule : MappingModule
    {
        public UnmatchedModule()
        {
            DefineMap<Unmatched, UnmatchedDto>().IncludeMembers(s => s.Profile);
        }
    }

    public class IncludeBaseModule : MappingModule
    {
        public IncludeBaseModule()
        {
            DefineMap<BaseSource, BaseDest>().IncludeMembers(s => s.First);
            DefineMap<DerivedSource, DerivedDest>().IncludeBase<BaseSource, BaseDest>().IncludeMembers(s => s.Second);
        }
    }

    private static readonly MapEngine Engine = new(new BasicModule());

    [Fact]
    public void ChildPropertiesAndFields_AreInlined()
    {
        var dto = Engine.Map<Account, AccountDto>(new Account { Id = 3, Profile = new Profile { Email = "a@b.c", Age = 41, Nickname = "ace" } });

        Assert.Equal(3, dto.Id);
        Assert.Equal("a@b.c", dto.Email);
        Assert.Equal(41, dto.Age);
        Assert.Equal("ace", dto.Nickname);
    }

    [Fact]
    public void NullChild_YieldsDefaults()
    {
        var dto = Engine.Map<Account, AccountDto>(new Account { Id = 3, Profile = null });

        Assert.Equal(3, dto.Id);
        Assert.Null(dto.Email);
        Assert.Equal(0, dto.Age);
        Assert.Null(dto.Nickname);
    }

    [Fact]
    public void SourceMembersWin_ThenIncludedMembersInOrder()
    {
        var source = new Composite
        {
            Title = "title",
            Name = "root",
            First = new First { Name = "first", Shared = "from-first" },
            Second = new Second { Shared = "from-second", Extra = "extra" }
        };

        var dto = Engine.Map<Composite, CompositeDto>(source);

        Assert.Equal("title", dto.Title);
        Assert.Equal("root", dto.Name);
        Assert.Equal("from-first", dto.Shared);
        Assert.Equal("extra", dto.Extra);
    }

    [Fact]
    public void ChainedCalls_AreTriedInCallOrder()
    {
        var source = new Composite { First = new First { Shared = "from-first" }, Second = new Second { Shared = "from-second", Extra = "extra" } };

        var dto = Engine.Map<Composite, CompositeChainedDto>(source);

        Assert.Equal("from-second", dto.Shared);
        Assert.Equal("extra", dto.Extra);
    }

    [Fact]
    public void FirstChildNull_FallsBackToDefaultNotToSecondChild()
    {
        // The match is decided by type, not by value: First.Shared matches, so a null First yields null.
        var dto = Engine.Map<Composite, CompositeDto>(new Composite { First = null, Second = new Second { Shared = "from-second" } });

        Assert.Null(dto.Shared);
    }

    [Fact]
    public void NestedChain_AndFlatteningInsideChild_Work()
    {
        var dto = Engine.Map<Root, RootDto>(new Root { Child = new Child { GrandChild = new GrandChild { Code = "X1", Address = new Address { City = "Oslo" } } } });

        Assert.Equal("X1", dto.Code);
        Assert.Equal("Oslo", dto.AddressCity);
    }

    [Fact]
    public void NestedChain_WithNullIntermediates_YieldsDefaults()
    {
        var noChild = Engine.Map<Root, RootDto>(new Root { Child = null });
        var noGrandChild = Engine.Map<Root, RootDto>(new Root { Child = new Child { GrandChild = null } });

        Assert.Null(noChild.Code);
        Assert.Null(noChild.AddressCity);
        Assert.Null(noGrandChild.Code);
        Assert.Null(noGrandChild.AddressCity);
    }

    [Fact]
    public void StructChild_IsInlined()
    {
        var dto = Engine.Map<Shape, ShapeDto>(new Shape { Origin = new Point { X = 4, Y = 5 } });

        Assert.Equal(4, dto.X);
        Assert.Equal(5, dto.Y);
    }

    [Fact]
    public void ForPropertyRules_OverrideIncludedMembers()
    {
        var engine = new MapEngine(new OverrideModule());

        var dto = engine.Map<Order, OrderDto>(new Order { Profile = new Profile { Email = "a@b.c", Age = 41, Nickname = "ace" } });

        Assert.Equal("override", dto.Email);
        Assert.Equal(99, dto.Age);
        Assert.Null(dto.Nickname);
    }

    [Fact]
    public void Fallback_AppliesWhenChildIsNull()
    {
        var engine = new MapEngine(new FallbackModule());

        Assert.Equal("none", engine.Map<Order, OrderDto>(new Order { Profile = null }).Email);
        Assert.Equal("a@b.c", engine.Map<Order, OrderDto>(new Order { Profile = new Profile { Email = "a@b.c" } }).Email);
    }

    [Fact]
    public void ConstructorParameters_AreResolvedFromIncludedMembers()
    {
        var record = Engine.Map<Account, AccountRecord>(new Account { Id = 8, Profile = new Profile { Email = "r@s.t", Age = 22 } });

        Assert.Equal(8, record.Id);
        Assert.Equal("r@s.t", record.Email);
        Assert.Equal(22, record.Age);
    }

    [Fact]
    public void Validation_PassesForDestinationAndSourceMemberLists()
    {
        var engine = new MapEngine(new ValidationModule());

        engine.AssertConfigurationIsValid();
    }

    [Fact]
    public void Validation_ReportsMembersNoIncludedChildSupplies()
    {
        var error = Assert.Single(new MapEngine(new UnmatchedModule()).ValidateConfiguration().Errors);

        Assert.Contains("Missing", error.UnmappedProperties);
        Assert.DoesNotContain("Email", error.UnmappedProperties);
    }

    [Fact]
    public void IncludeBase_InheritsIncludedMembers_AndOwnIncludedMembersComeFirst()
    {
        var engine = new MapEngine(new IncludeBaseModule());
        var descriptor = engine.FindDescriptor(typeof(DerivedSource), typeof(DerivedDest))!;

        var dto = engine.Map<DerivedSource, DerivedDest>(new DerivedSource
        {
            First = new First { Name = "first", Shared = "from-first" },
            Second = new Second { Shared = "from-second", Extra = "extra" }
        });

        Assert.Equal(new[] { "Second", "First" }, descriptor.IncludedMembers.Select(chain => chain[0].Name).ToArray());
        Assert.Equal("from-second", dto.Shared);
        Assert.Equal("first", dto.Name);
        Assert.Equal("extra", dto.Extra);
    }

    [Fact]
    public void ProjectOnto_ReadsIncludedMembers()
    {
        var query = new[]
        {
            new ProjectionSource { Id = 1, Profile = new Profile { Email = "p@q.r", Age = 30 } }
        }.AsQueryable();

        var projected = query.ProjectOnto<ProjectionDto>(Engine).Single();

        Assert.Equal(1, projected.Id);
        Assert.Equal("p@q.r", projected.Email);
        Assert.Equal(30, projected.Age);
    }

    [Fact]
    public void GeneratedCode_IsUsed_WhenEnabled()
    {
        var info = Engine.GetPlanInfo(typeof(Account), typeof(AccountDto));
        var nested = Engine.GetPlanInfo(typeof(Root), typeof(RootDto));

        Assert.True(GeneratedEnabled == (info.Kind == MapPlanKind.Generated), info.Kind + ": " + info.Reason);
        Assert.True(GeneratedEnabled == (nested.Kind == MapPlanKind.Generated), nested.Kind + ": " + nested.Reason);
    }

    [Fact]
    public void Descriptor_ExposesIncludedMemberChains()
    {
        var descriptor = Engine.FindDescriptor(typeof(Root), typeof(RootDto))!;

        var chain = Assert.Single(descriptor.IncludedMembers);
        Assert.Equal(new[] { "Child", "GrandChild" }, chain.Select(m => m.Name).ToArray());
    }

    // Review fixes: Nullable<T> child, private getter in a child, conversions in the expression.
    public struct Dimensions { public int Width { get; set; } public string Unit { get; set; } }
    public class Box { public int Id { get; set; } public Dimensions? Size { get; set; } }
    public class BoxDto { public int Id { get; set; } public int Width { get; set; } public string? Unit { get; set; } }
    public class Secretive { public string Name { private get; set; } = ""; public string Code { get; set; } = ""; public string Reveal() => Name; }
    public class Holder { public Secretive? Inner { get; set; } }
    public class HolderDto { public string? Code { get; set; } public string? Name { get; set; } }
    public class Raw { public string Name { get; set; } = "raw"; }
    public class Normalized { public string Name { get; set; } = ""; public static implicit operator Normalized(Raw raw) => new() { Name = "normalized" }; }
    public class RawHolder { public Raw Raw { get; set; } = new(); }
    public class RawHolderDto { public string? Name { get; set; } }

    public class ReviewFixesModule : MappingModule
    {
        public ReviewFixesModule()
        {
            DefineMap<Box, BoxDto>().IncludeMembers(s => s.Size!.Value);
            DefineMap<Holder, HolderDto>().IncludeMembers(s => s.Inner);
            DefineMap<RawHolder, RawHolderDto>().IncludeMembers(s => (object)s.Raw);
        }
    }

    private static readonly MapEngine ReviewEngine = new(new ReviewFixesModule());

    [Fact]
    public void NullableStructChild_WithoutValue_YieldsDefaults()
    {
        var empty = ReviewEngine.Map<Box, BoxDto>(new Box { Id = 1, Size = null });
        var full = ReviewEngine.Map<Box, BoxDto>(new Box { Id = 2, Size = new Dimensions { Width = 7, Unit = "cm" } });
        var info = ReviewEngine.GetPlanInfo(typeof(Box), typeof(BoxDto));

        Assert.Equal(1, empty.Id);
        Assert.Equal(0, empty.Width);
        Assert.Null(empty.Unit);
        Assert.Equal(7, full.Width);
        Assert.Equal("cm", full.Unit);
        Assert.True(GeneratedEnabled == (info.Kind == MapPlanKind.Generated), info.Kind + ": " + info.Reason);
    }

    [Fact]
    public void PrivateGetterInChild_DoesNotBreakGeneratedCode()
    {
        // Before the fix the generator emitted a read of the private getter and this project failed to compile.
        var dto = ReviewEngine.Map<Holder, HolderDto>(new Holder { Inner = new Secretive { Name = "hidden", Code = "C1" } });

        Assert.Equal("C1", dto.Code);
        Assert.Equal("hidden", dto.Name);
    }

    [Fact]
    public void ExplicitCastToObject_IsAccepted()
    {
        Assert.Equal("raw", ReviewEngine.Map<RawHolder, RawHolderDto>(new RawHolder()).Name);
    }

    public class UserConversionModule : MappingModule
    {
        public UserConversionModule() { DefineMap<RawHolder, RawHolderDto>().IncludeMembers(s => (Normalized)s.Raw); }
    }

    public class BaseCastModule : MappingModule
    {
        public BaseCastModule() { DefineMap<Holder, HolderDto>().IncludeMembers(s => (IComparable)(object)s.Inner!); }
    }

    [Fact]
    public void ConversionsOtherThanBoxing_AreRejected()
    {
        var userDefined = Assert.Throws<AutoMapSharpConfigurationException>(() => new UserConversionModule());
        Assert.Throws<AutoMapSharpConfigurationException>(() => new BaseCastModule());
        Assert.Contains("IncludeMembers", userDefined.Message);
    }

    public class InvalidIdentityModule : MappingModule
    {
        public InvalidIdentityModule() { DefineMap<Account, AccountDto>().IncludeMembers(s => s); }
    }

    public class InvalidMethodModule : MappingModule
    {
        public InvalidMethodModule() { DefineMap<Account, AccountDto>().IncludeMembers(s => s.ToString()); }
    }

    public class NullExpressionModule : MappingModule
    {
        public NullExpressionModule() { DefineMap<Account, AccountDto>().IncludeMembers(null!); }
    }

    [Fact]
    public void InvalidExpressions_AreRejected()
    {
        Assert.Throws<AutoMapSharpConfigurationException>(() => new InvalidIdentityModule());
        Assert.Throws<AutoMapSharpConfigurationException>(() => new InvalidMethodModule());
        Assert.Throws<ArgumentNullException>(() => new NullExpressionModule());
    }
}
