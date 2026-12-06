using System;
using Xunit;

namespace AutoMapSharp.Tests;

/// <summary>
/// Polymorphic dispatch through Include and IncludeAllDerived: mapping into an existing destination object,
/// and choosing the most specific map when sources are interfaces. CI runs these with and without generated code.
/// </summary>
public class PolymorphicDispatchTests
{
    public class DispatchParent { public int A { get; set; } }
    public class DispatchChild : DispatchParent { public int B { get; set; } }
    public class DispatchGrandchild : DispatchChild { public int C { get; set; } }
    public class DispatchParentDto { public int A { get; set; } }
    public class DispatchChildDto : DispatchParentDto { public int B { get; set; } }
    public class DispatchGrandchildDto : DispatchChildDto { public int C { get; set; } }
    public class UnrelatedDto { }

    public class DispatchHolderSource { public DispatchParent? Item { get; set; } }
    public class DispatchHolderDto { public DispatchParentDto? Item { get; set; } }

    public class ExistingDestinationModule : MappingModule
    {
        public ExistingDestinationModule()
        {
            DefineMap<DispatchParent, DispatchParentDto>().Include<DispatchChild, DispatchChildDto>().Include<DispatchGrandchild, DispatchGrandchildDto>();
            DefineMap<DispatchChild, DispatchChildDto>();
            DefineMap<DispatchGrandchild, DispatchGrandchildDto>();
            DefineMap<DispatchHolderSource, DispatchHolderDto>();
        }
    }

    private static MapEngine CreateEngine() => new(new ExistingDestinationModule());

    [Fact]
    public void ExistingMidTierDestination_IsMappedInPlace()
    {
        var existing = new DispatchChildDto();
        var result = CreateEngine().Map<DispatchParent, DispatchParentDto>(new DispatchGrandchild { A = 1, B = 2, C = 3 }, existing);
        Assert.Same(existing, result);
        Assert.Equal(1, existing.A);
        Assert.Equal(2, existing.B);
    }

    [Fact]
    public void ExistingMostDerivedDestination_IsMappedInPlace()
    {
        var existing = new DispatchGrandchildDto();
        var result = CreateEngine().Map<DispatchParent, DispatchParentDto>(new DispatchGrandchild { A = 1, B = 2, C = 3 }, existing);
        Assert.Same(existing, result);
        Assert.Equal(3, existing.C);
    }

    [Fact]
    public void NoExistingDestination_StillPicksMostSpecificMap()
    {
        Assert.IsType<DispatchGrandchildDto>(CreateEngine().Map<DispatchParent, DispatchParentDto>(new DispatchGrandchild()));
    }

    [Fact]
    public void ExistingBaseDestination_FallsBackToBaseMapInPlace()
    {
        var existing = new DispatchParentDto();
        var result = CreateEngine().Map<DispatchParent, DispatchParentDto>(new DispatchGrandchild { A = 1, B = 2, C = 3 }, existing);
        Assert.Same(existing, result);
        Assert.Equal(1, existing.A);
    }

    [Fact]
    public void NonGenericMap_ExistingDestination_IsMappedInPlace()
    {
        var existing = new DispatchChildDto();
        var result = CreateEngine().Map(new DispatchGrandchild { A = 1, B = 2, C = 3 }, existing, typeof(DispatchParent), typeof(DispatchParentDto));
        Assert.Same(existing, result);
        Assert.Equal(2, existing.B);
    }

    [Fact]
    public void NonGenericMap_ExistingBaseDestination_FallsBackInPlace()
    {
        var existing = new DispatchParentDto();
        var result = CreateEngine().Map(new DispatchGrandchild { A = 1, B = 2, C = 3 }, existing, typeof(DispatchParent), typeof(DispatchParentDto));
        Assert.Same(existing, result);
        Assert.Equal(1, existing.A);
    }

    [Fact]
    public void NonGenericMap_IncompatibleDestinationObject_KeepsCurrentBehaviour()
    {
        var result = CreateEngine().Map(new DispatchGrandchild { C = 3 }, new UnrelatedDto(), typeof(DispatchParent), typeof(DispatchParentDto));
        var grandchild = Assert.IsType<DispatchGrandchildDto>(result);
        Assert.Equal(3, grandchild.C);
    }

    [Fact]
    public void NestedMember_ExistingMidTierDestination_IsMappedInPlace()
    {
        var originalItem = new DispatchChildDto();
        var existing = new DispatchHolderDto { Item = originalItem };
        var result = CreateEngine().Map<DispatchHolderSource, DispatchHolderDto>(
            new DispatchHolderSource { Item = new DispatchGrandchild { A = 1, B = 2, C = 3 } }, existing);
        Assert.Same(existing, result);
        Assert.Same(originalItem, result.Item);
        Assert.Equal(2, originalItem.B);
    }

    public interface IDispatchBase { }
    public interface IDispatchSpecial : IDispatchBase { }
    public class DispatchImpl : IDispatchSpecial { }
    public class DispatchPlain : IDispatchBase { }
    public class DispatchBaseDto { }
    public class DispatchSpecialDto : DispatchBaseDto { }
    public class DispatchMidDto : DispatchBaseDto { }
    public class DispatchGeneralDto : DispatchMidDto { }

    public class GeneralFirstModule : MappingModule
    {
        public GeneralFirstModule()
        {
            DefineMap<IDispatchBase, DispatchBaseDto>().Include<IDispatchBase, DispatchGeneralDto>().Include<IDispatchSpecial, DispatchSpecialDto>();
            DefineMap<IDispatchBase, DispatchGeneralDto>();
            DefineMap<IDispatchSpecial, DispatchSpecialDto>();
        }
    }

    public class SpecialFirstModule : MappingModule
    {
        public SpecialFirstModule()
        {
            DefineMap<IDispatchBase, DispatchBaseDto>().Include<IDispatchSpecial, DispatchSpecialDto>().Include<IDispatchBase, DispatchGeneralDto>();
            DefineMap<IDispatchSpecial, DispatchSpecialDto>();
            DefineMap<IDispatchBase, DispatchGeneralDto>();
        }
    }

    [Theory]
    [InlineData(typeof(GeneralFirstModule))]
    [InlineData(typeof(SpecialFirstModule))]
    public void InterfaceSpecificity_MoreDerivedInterfaceWinsOverDeeperDestination(Type moduleType)
    {
        var engine = new MapEngine((MappingModule)Activator.CreateInstance(moduleType)!);
        Assert.IsType<DispatchSpecialDto>(engine.Map<IDispatchBase, DispatchBaseDto>(new DispatchImpl()));
        Assert.IsType<DispatchGeneralDto>(engine.Map<IDispatchBase, DispatchBaseDto>(new DispatchPlain()));
    }

    public class IncludeAllDerivedInterfaceModule : MappingModule
    {
        public IncludeAllDerivedInterfaceModule()
        {
            DefineMap<IDispatchBase, DispatchBaseDto>().IncludeAllDerived();
            DefineMap<IDispatchBase, DispatchGeneralDto>();
            DefineMap<IDispatchSpecial, DispatchSpecialDto>();
        }
    }

    [Fact]
    public void IncludeAllDerived_InterfaceSpecificity()
    {
        var engine = new MapEngine(new IncludeAllDerivedInterfaceModule());
        Assert.IsType<DispatchSpecialDto>(engine.Map<IDispatchBase, DispatchBaseDto>(new DispatchImpl()));
    }

    public class EqualSpecificityModule : MappingModule
    {
        public EqualSpecificityModule()
        {
            DefineMap<IDispatchBase, DispatchBaseDto>().Include<IDispatchSpecial, DispatchSpecialDto>().Include<IDispatchSpecial, DispatchMidDto>();
            DefineMap<IDispatchSpecial, DispatchSpecialDto>();
            DefineMap<IDispatchSpecial, DispatchMidDto>();
        }
    }

    [Fact]
    public void EqualSpecificity_KeepsRegistrationOrder()
    {
        var engine = new MapEngine(new EqualSpecificityModule());
        Assert.IsType<DispatchSpecialDto>(engine.Map<IDispatchBase, DispatchBaseDto>(new DispatchImpl()));
    }
}
