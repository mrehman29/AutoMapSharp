using AutoMapSharp;
using AutoMapSharp.Configuration;
using Xunit;

namespace AutoMapSharp.Tests;

public class MemberValueResolverTests
{
    public sealed class Source { public string? Name { get; set; } }
    public sealed class NestedSource { public Child? Customer { get; set; } }
    public sealed class Child { public string? City { get; set; } }
    public sealed class PathDestination { public NestedDestination? Nested { get; set; } }
    public sealed class NestedDestination { public string? Value { get; set; } }
    public sealed class Destination { public string? Value { get; set; } }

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
}
