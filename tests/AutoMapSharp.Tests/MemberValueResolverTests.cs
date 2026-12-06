using AutoMapSharp;
using AutoMapSharp.Configuration;
using AutoMapSharp.Exceptions;
using AutoMapSharp.Generated;
using AutoMapSharp.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using Xunit;

namespace AutoMapSharp.Tests;

public class MemberValueResolverTests
{
    public sealed class Source { public string? Name { get; set; } public int Number { get; set; } }
    public sealed class NestedSource { public Child? Customer { get; set; } }
    public sealed class Child { public string? City { get; set; } }
    public sealed class PathDestination { public NestedDestination? Nested { get; set; } }
    public sealed class NestedDestination { public string? Value { get; set; } }
    public sealed class Destination { public string? Value { get; set; } }
    public sealed class EmptySource { public string? Other { get; set; } }
    public sealed class ConventionSource { public string? Value { get; set; } }
    public sealed class NumericSource { public int Value { get; set; } }
    public sealed class NumericDestination { public string? Value { get; set; } }
    public sealed record CtorDestination(string Value);
    public sealed class DiMarker { public string Suffix => "!"; }
    public sealed class DiSource { public string? Input { get; set; } }
    public sealed class DiDestination { public string? Output { get; set; } }

    public sealed class Resolver : IMemberValueResolver<Source, Destination, string?, string?>
    {
        public string? Resolve(Source source, Destination destination, string? sourceMember, string? destMember, ResolutionContext context) => $"{sourceMember}:{destMember}";
    }

    public sealed class Module : MappingModule
    {
        public Module() => DefineMap<Source, Destination>()
            .ForProperty(d => d.Value, o => o.MapWith<Resolver, string?>(s => s.Name));
    }

    public sealed class NestedModule : MappingModule
    {
        public NestedModule() => DefineMap<NestedSource, Destination>()
            .ForProperty(d => d.Value, o => o.MapWith<NestedResolver, string?>(s => s.Customer!.City));
    }

    public sealed class NestedResolver : IMemberValueResolver<NestedSource, Destination, string?, string?>
    {
        public string? Resolve(NestedSource source, Destination destination, string? sourceMember, string? destMember, ResolutionContext context) => sourceMember ?? "missing";
    }

    public sealed class PathModule : MappingModule
    {
        public PathModule() => DefineMap<Source, PathDestination>()
            .ForPath(d => d.Nested!.Value, o => o.MapWith<PathResolver, string?>(s => s.Name));
    }

    public sealed class PathResolver : IMemberValueResolver<Source, PathDestination, string?, string?>
    {
        public string? Resolve(Source source, PathDestination destination, string? sourceMember, string? destMember, ResolutionContext context) => $"{sourceMember}:{destMember}";
    }

    public sealed class MultiResolver : IMemberValueResolver<Source, Destination, int, string?>, IMemberValueResolver<Source, Destination, int, int>
    {
        string? IMemberValueResolver<Source, Destination, int, string?>.Resolve(Source s, Destination d, int v, string? old, ResolutionContext c) => $"text:{v}";
        int IMemberValueResolver<Source, Destination, int, int>.Resolve(Source s, Destination d, int v, int old, ResolutionContext c) => v + old;
    }

    public sealed class StringMemberResolver : IMemberValueResolver<Source, Destination, string?, string?>
    {
        public string? Resolve(Source s, Destination d, string? v, string? old, ResolutionContext c) => v;
    }

    public sealed class CtorResolver : IMemberValueResolver<Source, CtorDestination, string?, string>
    {
        public string Resolve(Source s, CtorDestination d, string? v, string old, ResolutionContext c) => $"resolved:{v}";
    }

    public sealed class PassThroughResolver : IMemberValueResolver<Source, Destination, string?, string?>
    {
        public string? Resolve(Source s, Destination d, string? v, string? old, ResolutionContext c) => v;
    }

    public sealed class ConventionResolver : IMemberValueResolver<ConventionSource, Destination, string?, string?>
    {
        public string? Resolve(ConventionSource s, Destination d, string? v, string? old, ResolutionContext c) => $"[{v}]";
    }

    public sealed class NoMatchResolver : IMemberValueResolver<EmptySource, Destination, string?, string?>
    {
        public string? Resolve(EmptySource s, Destination d, string? v, string? old, ResolutionContext c) => v;
    }

    public sealed class DiResolver : IMemberValueResolver<DiSource, DiDestination, string?, string?>
    {
        private readonly DiMarker _marker;
        public DiResolver(DiMarker marker) => _marker = marker;
        public string? Resolve(DiSource s, DiDestination d, string? v, string? old, ResolutionContext c) => v + _marker.Suffix;
    }

    public sealed class NumericModule : MappingModule
    {
        public NumericModule() => DefineMap<NumericSource, NumericDestination>()
            .ForProperty(d => d.Value, o => o.MapWith<IntToStringResolver, int>(s => s.Value));
    }

    public sealed class IntToStringResolver : IMemberValueResolver<NumericSource, NumericDestination, int, string?>
    {
        public string? Resolve(NumericSource s, NumericDestination d, int v, string? old, ResolutionContext c) => $"{v}:{old}";
    }

    public sealed class CtorModule : MappingModule
    {
        public CtorModule() => DefineMap<Source, CtorDestination>()
            .ForProperty(d => d.Value, o => o.MapWith<CtorResolver, string?>(s => s.Name));
    }

    public sealed class CtorShadowModule : MappingModule
    {
        public CtorShadowModule() => DefineMap<Source, CtorDestination>()
            .ForProperty(d => d.Value, o => o.MapWith<CtorResolver, string?>(s => s.Name))
            .ForCtorParam("value", o => o.MapSource(s => s.Name));
    }

    public sealed class ConventionMemberModule : MappingModule
    {
        public ConventionMemberModule() => DefineMap<ConventionSource, Destination>()
            .ForProperty(d => d.Value, o => o.MapWith(typeof(ConventionResolver)));
    }

    public sealed class MissingMemberModule : MappingModule
    {
        public MissingMemberModule() => DefineMap<EmptySource, Destination>()
            .ForProperty(d => d.Value, o => o.MapWith(typeof(NoMatchResolver)));
    }

    public sealed class DiModule : MappingModule
    {
        public DiModule() => DefineMap<DiSource, DiDestination>()
            .ForProperty(d => d.Output, o => o.MapWith<DiResolver, string?>(s => s.Input));
    }

    public sealed class PropertyResolver : IPropertyResolver<ConventionSource, Destination, string?>
    {
        public string? Resolve(ConventionSource s, Destination d, ResolutionContext c) => s.Value;
    }

    [Fact]
    public void Resolver_receives_source_member_and_existing_destination_member()
    {
        var engine = new MapEngine(new Module());
        var destination = new Destination { Value = "old" };

        var result = engine.Map(new Source { Name = "new" }, destination);

        Assert.Same(destination, result);
        Assert.Equal("new:old", result.Value);
    }

    [Fact]
    public void Resolver_receives_default_destination_member_when_creating_destination()
    {
        var result = new MapEngine(new Module()).Map<Destination>(new Source { Name = "new" });
        Assert.Equal("new:", result.Value);
    }

    [Fact]
    public void Resolver_source_member_chain_is_null_safe()
    {
        var result = new MapEngine(new NestedModule()).Map<Destination>(new NestedSource());
        Assert.Equal("missing", result.Value);
    }

    [Fact]
    public void ForPath_member_resolver_receives_default_destination_member()
    {
        var existing = new PathDestination { Nested = new NestedDestination { Value = "old" } };
        var result = new MapEngine(new PathModule()).Map(new Source { Name = "new" }, existing);
        Assert.Same(existing, result);
        Assert.Equal("new:", result.Nested!.Value);
    }

    [Fact]
    public void Multi_interface_resolver_selects_destination_member_interface()
    {
        var module = new MappingModuleForMulti();
        var result = new MapEngine(module).Map<Destination>(new Source { Number = 12 });
        Assert.Equal("text:12", result.Value);
    }

    public sealed class MappingModuleForMulti : MappingModule
    {
        public MappingModuleForMulti() => DefineMap<Source, Destination>()
            .ForProperty(d => d.Value, o => o.MapWith<MultiResolver, int>(s => s.Number));
    }

    [Fact]
    public void Value_type_dest_member_receives_existing_value()
    {
        var existing = new NumericDestination { Value = "old" };
        var result = new MapEngine(new NumericModule()).Map(new NumericSource { Value = 7 }, existing);
        Assert.Equal("7:old", result.Value);
    }

    [Fact]
    public void Non_generic_map_with_uses_map_source_and_conventions_and_errors_without_source()
    {
        var configured = new MappingModuleForNamedSource();
        Assert.Equal("named", new MapEngine(configured).Map<Destination>(new Source { Name = "named" }).Value);
        Assert.Equal("[convention]", new MapEngine(new ConventionMemberModule()).Map<Destination>(new ConventionSource { Value = "convention" }).Value);
        Assert.Throws<AutoMapSharpConfigurationException>(() => new MapEngine(new MissingMemberModule()).Map<Destination>(new EmptySource()));
    }

    public sealed class MappingModuleForNamedSource : MappingModule
    {
        public MappingModuleForNamedSource() => DefineMap<Source, Destination>()
            .ForProperty(d => d.Value, o => o.MapWith(typeof(StringMemberResolver)).MapSource(s => s.Name));
    }

    [Fact]
    public void Assembly_scan_registers_member_resolver_and_injects_dependency()
    {
        var services = new ServiceCollection();
        services.AddSingleton<DiMarker>();
        services.AddAutoMapSharp(typeof(DiModule));
        using var provider = services.BuildServiceProvider();
        var result = provider.GetRequiredService<IMapEngine>().Map<DiDestination>(new DiSource { Input = "di" });
        Assert.Equal("di!", result.Output);
    }

    [Fact]
    public void Constructor_backed_property_uses_resolver_unless_ctor_rule_shadows_it()
    {
        var source = new Source { Name = "ctor" };
        Assert.Equal("resolved:ctor", new MapEngine(new CtorModule()).Map<CtorDestination>(source).Value);
        Assert.Equal("ctor", new MapEngine(new CtorShadowModule()).Map<CtorDestination>(source).Value);
    }

    public sealed class CompositionModule : MappingModule
    {
        public CompositionModule() => DefineMap<Source, Destination>()
            .ForProperty(d => d.Value, o => o.MapWith<PassThroughResolver, string?>(s => s.Name)
                .PreCondition(s => s.Name != "skip")
                .If((s, d, value) => value != "[reject]")
                .Fallback("fallback")
                .AddTransform(value => $"[{value}]"));
    }

    [Fact]
    public void Resolver_composes_with_precondition_condition_fallback_and_transform()
    {
        var engine = new MapEngine(new CompositionModule());
        Assert.Equal("[fallback]", engine.Map<Destination>(new Source()).Value);
        Assert.Equal("old", engine.Map(new Source { Name = "skip" }, new Destination { Value = "old" }).Value);
        Assert.Equal("old", engine.Map(new Source { Name = "reject" }, new Destination { Value = "old" }).Value);
    }

    [Fact]
    public void Validation_tracks_explicit_and_convention_member_resolver_sources_only()
    {
        new MapEngine(new Module()).AssertConfigurationIsValid();
        var explicitModule = new MappingModuleForValidation();
        new MapEngine(explicitModule).AssertConfigurationIsValid();
        new MapEngine(new ConventionMemberModule()).AssertConfigurationIsValid();
        var propertyMap = new MappingModuleForPropertyValidation();
        Assert.Throws<AutoMapSharpConfigurationException>(() => new MapEngine(propertyMap).AssertConfigurationIsValid());
    }

    public sealed class MappingModuleForValidation : MappingModule
    {
        public MappingModuleForValidation() => DefineMap<Source, Destination>()
            .ValidateMembers(MemberList.Source)
            .ForSourceMember(s => s.Number, o => o.DoNotValidate())
            .ForProperty(d => d.Value, o => o.MapWith<StringMemberResolver, string?>(s => s.Name));
    }

    public sealed class MappingModuleForPropertyValidation : MappingModule
    {
        public MappingModuleForPropertyValidation() => DefineMap<ConventionSource, Destination>()
            .ValidateMembers(MemberList.Source)
            .ForProperty(d => d.Value, o => o.MapWith(typeof(PropertyResolver)));
    }

    [Fact]
    public void Projection_rejects_member_resolver_and_plan_falls_back_to_compiled()
    {
        var engine = new MapEngine(new Module());
        var exception = Assert.Throws<AutoMapSharpConfigurationException>(() => new[] { new Source() }.AsQueryable().ProjectOnto<Destination>(engine).ToList());
        Assert.Contains("resolver", exception.Message, StringComparison.OrdinalIgnoreCase);
        var expectedKind = Environment.GetEnvironmentVariable("AUTOMAPSHARP_PREFER_INTERPRETATION") == "1"
            ? MapPlanKind.Interpreted
            : MapPlanKind.Compiled;
        Assert.Equal(expectedKind, engine.GetPlanInfo(typeof(Source), typeof(Destination)).Kind);
    }

    private sealed class QueryableAndNullListSource
    {
        public IQueryable<int> Items { get; set; } = new[] { 1, 2, 3 }.AsQueryable();
        public System.Collections.Generic.List<int>? NullList { get; set; }
    }

    private sealed class QueryableAndNullListDestination
    {
        public int Count { get; set; }
        public bool WasNull { get; set; }
    }

    private sealed class QueryableCountResolver : IMemberValueResolver<QueryableAndNullListSource, QueryableAndNullListDestination, IQueryable<int>, int>
    {
        public int Resolve(QueryableAndNullListSource source, QueryableAndNullListDestination destination, IQueryable<int> sourceMember, int destMember, ResolutionContext context)
            => sourceMember.Count();
    }

    private sealed class NullListCheckResolver : IMemberValueResolver<QueryableAndNullListSource, QueryableAndNullListDestination, System.Collections.Generic.List<int>?, bool>
    {
        public bool Resolve(QueryableAndNullListSource source, QueryableAndNullListDestination destination, System.Collections.Generic.List<int>? sourceMember, bool destMember, ResolutionContext context)
            => sourceMember is null;
    }

    private sealed class QueryableAndNullListModule : MappingModule
    {
        public QueryableAndNullListModule() => DefineMap<QueryableAndNullListSource, QueryableAndNullListDestination>()
            .ForProperty(d => d.Count, o => o.MapWith<QueryableCountResolver, IQueryable<int>>(s => s.Items))
            .ForProperty(d => d.WasNull, o => o.MapWith<NullListCheckResolver, System.Collections.Generic.List<int>?>(s => s.NullList));
    }

    [Fact]
    public void Member_resolver_receives_queryable_and_null_list_without_collection_conversion()
    {
        var engine = new MapEngine(new QueryableAndNullListModule());
        var result = engine.Map<QueryableAndNullListSource, QueryableAndNullListDestination>(new QueryableAndNullListSource());
        Assert.Equal(3, result.Count);
        Assert.True(result.WasNull);
    }

    private sealed class ObjectDestHolder { public object? Value { get; set; } }

    private sealed class NarrowStringResolver : IMemberValueResolver<Source, ObjectDestHolder, string, string>
    {
        public string Resolve(Source source, ObjectDestHolder destination, string sourceMember, string destMember, ResolutionContext context)
            => $"{sourceMember}:{destMember ?? "none"}";
    }

    private sealed class ObjectDestModule : MappingModule
    {
        public ObjectDestModule() => DefineMap<Source, ObjectDestHolder>()
            .ForProperty(d => d.Value, o => o.MapSource(s => s.Name!).MapWith(typeof(NarrowStringResolver)));
    }

    [Fact]
    public void Member_resolver_with_narrower_destMember_passes_default_when_existing_value_is_incompatible()
    {
        var engine = new MapEngine(new ObjectDestModule());
        var dest = new ObjectDestHolder { Value = new object() };
        engine.Map(new Source { Name = "ok" }, dest);
        Assert.Equal("ok:none", dest.Value);
    }

    private sealed class SkippedMemberResolverModule : MappingModule
    {
        public SkippedMemberResolverModule() => DefineMap<Source, Destination>()
            .ValidateMembers(MemberList.Source)
            .ForProperty(d => d.Value, o => o.MapWith<Resolver, string?>(s => s.Name).Skip());
    }

    private sealed class ConstantAfterMemberResolverModule : MappingModule
    {
        public ConstantAfterMemberResolverModule() => DefineMap<Source, Destination>()
            .ValidateMembers(MemberList.Source)
            .ForProperty(d => d.Value, o => o.MapWith<Resolver, string?>(s => s.Name).UseValue("const"));
    }

    private sealed class ExplicitSourceWithPropertyOnlyResolverModule : MappingModule
    {
        public ExplicitSourceWithPropertyOnlyResolverModule() => DefineMap<Source, Destination>()
            .ValidateMembers(MemberList.Source)
            .ForProperty(d => d.Value, o => o.MapSource(s => s.Name).MapWith(typeof(PropertyResolver)));
    }

    [Fact]
    public void ValidateMembers_source_does_not_credit_skipped_constant_or_property_resolver_rules()
    {
        Assert.Throws<AutoMapSharpConfigurationException>(() => new MapEngine(new SkippedMemberResolverModule()).AssertConfigurationIsValid());
        Assert.Throws<AutoMapSharpConfigurationException>(() => new MapEngine(new ConstantAfterMemberResolverModule()).AssertConfigurationIsValid());
        Assert.Throws<AutoMapSharpConfigurationException>(() => new MapEngine(new ExplicitSourceWithPropertyOnlyResolverModule()).AssertConfigurationIsValid());
    }
}
