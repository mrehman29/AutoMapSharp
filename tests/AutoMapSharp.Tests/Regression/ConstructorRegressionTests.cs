using System;
using System.Collections.Generic;
using System.Linq;
using AutoMapSharp.Configuration;
using Xunit;

namespace AutoMapSharp.Tests.Regression;

public class ConstructorRegressionTests
{
    public class AddressEntity { public string City { get; set; } = ""; }
    public class LineEntity { public string Sku { get; set; } = ""; public int Quantity { get; set; } }

    public class OrderEntity
    {
        public int Id { get; set; }
        public AddressEntity? Shipping { get; set; }
        public AddressEntity? Billing { get; set; }
        public List<LineEntity> Lines { get; set; } = new();
    }

    public record AddressRecord(string City);
    public record LineRecord(string Sku, int Quantity);
    public record OrderRecord(int Id, AddressRecord Shipping, AddressRecord? Billing, IReadOnlyList<LineRecord> Lines);

    public class RecordModule : MappingModule
    {
        public RecordModule()
        {
            DefineMap<AddressEntity, AddressRecord>();
            DefineMap<LineEntity, LineRecord>();
            DefineMap<OrderEntity, OrderRecord>();
        }
    }

    [Fact]
    [Trait("Finding", "F09")]
    public void F09_RecordConstructor_MapsNestedRecordsAndCollections()
    {
        var engine = new MapEngine(new RecordModule());
        var entity = new OrderEntity
        {
            Id = 7,
            Shipping = new AddressEntity { City = "Oslo" },
            Billing = null,
            Lines = new() { new() { Sku = "A", Quantity = 2 }, new() { Sku = "B", Quantity = 1 } }
        };

        var result = engine.Map<OrderEntity, OrderRecord>(entity);

        Assert.Equal(7, result.Id);
        Assert.Equal("Oslo", result.Shipping.City);
        Assert.Null(result.Billing);
        Assert.Equal(new[] { "A", "B" }, result.Lines.Select(l => l.Sku));
        Assert.Equal(2, result.Lines[0].Quantity);
    }

    // --- Issue #75: ConfigurationValidator constructor consumption accounting ---

    public class CtorSource { public string Text { get; set; } = ""; public string Other { get; set; } = ""; public int Extra { get; set; } }
    public class CtorDest { public CtorDest(string text) { Value = text; } public string Value { get; } }
    public class ShadowDest { public string Text { get; set; } = ""; public ShadowDest(string text) { Text = text; } }

    public sealed class SourceOnlyResolver : IPropertyResolver<CtorSource, ShadowDest, string>
    {
        public string Resolve(CtorSource s, ShadowDest d, ResolutionContext c) => s.Text;
    }

    public sealed class MemberResolver : IMemberValueResolver<CtorSource, ShadowDest, string, string>
    {
        public string Resolve(CtorSource s, ShadowDest d, string sourceMember, string destMember, ResolutionContext c) => sourceMember;
    }

    public class ConvSource { public DateTime Value { get; set; } public string Extra { get; set; } = ""; }
    public class ConvDest { public int Text { get; set; } public string Extra { get; set; } = ""; }

    public class CtorUseValueModule : MappingModule
    {
        public CtorUseValueModule() => DefineMap<CtorSource, CtorDest>()
            .ValidateMembers(MemberList.Source)
            .ForCtorParam("text", o => o.UseValue("fixed"));
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_ForCtorParamUseValue_DoesNotConsumeSameNamedSourceMember()
    {
        var engine = new MapEngine(new CtorUseValueModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Text", "Other", "Extra" }.OrderBy(n => n), error.UnmappedSourceMembers.OrderBy(n => n));

        var result = engine.Map<CtorSource, CtorDest>(new CtorSource { Text = "t", Other = "o", Extra = 42 });
        Assert.Equal("fixed", result.Value);
    }

    public class CtorMapSourceModule : MappingModule
    {
        public CtorMapSourceModule() => DefineMap<CtorSource, CtorDest>()
            .ValidateMembers(MemberList.Source)
            .ForCtorParam("text", o => o.MapSource(s => s.Other));
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_ForCtorParamMapSource_ConsumesLambdaSource_NotSameNamedMember()
    {
        var engine = new MapEngine(new CtorMapSourceModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Extra", "Text" }.OrderBy(n => n), error.UnmappedSourceMembers.OrderBy(n => n));

        var result = engine.Map<CtorSource, CtorDest>(new CtorSource { Text = "t", Other = "o", Extra = 42 });
        Assert.Equal("o", result.Value);
    }

    public class CtorMapSourceMultiModule : MappingModule
    {
        public CtorMapSourceMultiModule() => DefineMap<CtorSource, CtorDest>()
            .ValidateMembers(MemberList.Source)
            .ForCtorParam("text", o => o.MapSource(s => s.Other + "#" + s.Extra));
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_ForCtorParamMapSource_MultiMemberLambda_ConsumesAllReferenced()
    {
        var engine = new MapEngine(new CtorMapSourceMultiModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Text" }, error.UnmappedSourceMembers);

        var result = engine.Map<CtorSource, CtorDest>(new CtorSource { Other = "o", Extra = 42 });
        Assert.Equal("o#42", result.Value);
    }

    public class CtorConventionModule : MappingModule
    {
        public CtorConventionModule() => DefineMap<CtorSource, CtorDest>().ValidateMembers(MemberList.Source);
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_ConventionMatchedCtorParam_StillConsumes()
    {
        var engine = new MapEngine(new CtorConventionModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Extra", "Other" }.OrderBy(n => n), error.UnmappedSourceMembers.OrderBy(n => n));

        var result = engine.Map<CtorSource, CtorDest>(new CtorSource { Text = "t", Other = "o", Extra = 42 });
        Assert.Equal("t", result.Value);
    }

    public class ForPropertyMapSourceModule : MappingModule
    {
        public ForPropertyMapSourceModule() => DefineMap<CtorSource, ShadowDest>()
            .ValidateMembers(MemberList.Source)
            .ForProperty(d => d.Text, o => o.MapSource(s => s.Other));
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_ForPropertyMapSource_OnCtorParamName_ConsumesLambdaSource()
    {
        var engine = new MapEngine(new ForPropertyMapSourceModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Extra", "Text" }.OrderBy(n => n), error.UnmappedSourceMembers.OrderBy(n => n));

        var result = engine.Map<CtorSource, ShadowDest>(new CtorSource { Text = "t", Other = "o", Extra = 42 });
        Assert.Equal("o", result.Text);
    }

    public class ForPropertySkipModule : MappingModule
    {
        public ForPropertySkipModule() => DefineMap<CtorSource, ShadowDest>()
            .ValidateMembers(MemberList.Source)
            .ForProperty(d => d.Text, o => o.Skip());
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_ForPropertySkip_OnCtorParamName_ConsumesNothing()
    {
        var engine = new MapEngine(new ForPropertySkipModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Extra", "Other", "Text" }.OrderBy(n => n), error.UnmappedSourceMembers.OrderBy(n => n));

        var result = engine.Map<CtorSource, ShadowDest>(new CtorSource { Text = "t", Other = "o", Extra = 42 });
        Assert.Null(result.Text);
    }

    public class ForPropertyUseValueModule : MappingModule
    {
        public ForPropertyUseValueModule() => DefineMap<CtorSource, ShadowDest>()
            .ValidateMembers(MemberList.Source)
            .ForProperty(d => d.Text, o => o.UseValue("fixed"));
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_ForPropertyUseValue_OnCtorParamName_ConsumesNothing()
    {
        var engine = new MapEngine(new ForPropertyUseValueModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Extra", "Other", "Text" }.OrderBy(n => n), error.UnmappedSourceMembers.OrderBy(n => n));

        var result = engine.Map<CtorSource, ShadowDest>(new CtorSource { Text = "t", Other = "o", Extra = 42 });
        Assert.Equal("fixed", result.Text);
    }

    public class NonGenericForPropertyModule : MappingModule
    {
        public NonGenericForPropertyModule() => DefineMap(typeof(CtorSource), typeof(ShadowDest))
            .ValidateMembers(MemberList.Source)
            .ForProperty("Text", o => o.MapSource("Other"));
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_ForPropertyNonGenericMapSourceString_OnCtorParamName()
    {
        var engine = new MapEngine(new NonGenericForPropertyModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Extra", "Text" }.OrderBy(n => n), error.UnmappedSourceMembers.OrderBy(n => n));

        var result = engine.Map<CtorSource, ShadowDest>(new CtorSource { Text = "t", Other = "o", Extra = 42 });
        Assert.Equal("o", result.Text);
    }

    public class MemberResolverModule : MappingModule
    {
        public MemberResolverModule() => DefineMap<CtorSource, ShadowDest>()
            .ValidateMembers(MemberList.Source)
            .ForProperty(d => d.Text, o => o.MapWith(typeof(MemberResolver)));
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_ForPropertyMemberResolver_OnCtorParamName_UsesConventionMatch()
    {
        var engine = new MapEngine(new MemberResolverModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Extra", "Other" }.OrderBy(n => n), error.UnmappedSourceMembers.OrderBy(n => n));

        var result = engine.Map<CtorSource, ShadowDest>(new CtorSource { Text = "t", Other = "o", Extra = 42 });
        Assert.Equal("t", result.Text);
    }

    public class PropertyResolverOnlyModule : MappingModule
    {
        public PropertyResolverOnlyModule() => DefineMap<CtorSource, ShadowDest>()
            .ValidateMembers(MemberList.Source)
            .ForProperty(d => d.Text, o => o.MapWith(typeof(SourceOnlyResolver)));
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_ForPropertyPropertyResolverOnly_OnCtorParamName_CreditsNothing()
    {
        var engine = new MapEngine(new PropertyResolverOnlyModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Extra", "Other", "Text" }.OrderBy(n => n), error.UnmappedSourceMembers.OrderBy(n => n));

        var result = engine.Map<CtorSource, ShadowDest>(new CtorSource { Text = "t", Other = "o", Extra = 42 });
        Assert.Equal("t", result.Text);
    }

    public class SkippedMapSourceModule : MappingModule
    {
        public SkippedMapSourceModule() => DefineMap<ConvSource, ConvDest>()
            .ValidateMembers(MemberList.Source)
            .ForProperty(d => d.Text, o => o.MapSource(s => s.Value).Skip());
    }

    [Fact]
    [Trait("Finding", "F75")]
    public void F75_SkippedMapSourceRule_OnOrdinaryMember_NoConversionProblem()
    {
        var engine = new MapEngine(new SkippedMapSourceModule());
        var error = engine.ValidateConfiguration().Errors.Single();
        Assert.Equal(new[] { "Value" }, error.UnmappedSourceMembers);
        Assert.Empty(error.Problems);
    }
}
