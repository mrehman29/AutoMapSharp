using System;

namespace AutoMapSharp;

/// <summary>Resolves a destination member using the source, destination, source member, and current destination member.</summary>
/// <typeparam name="TSource">The source object type.</typeparam>
/// <typeparam name="TDestination">The destination object type.</typeparam>
/// <typeparam name="TSourceMember">The source member type.</typeparam>
/// <typeparam name="TDestMember">The destination member type.</typeparam>
public interface IMemberValueResolver<in TSource, in TDestination, in TSourceMember, TDestMember>
{
    /// <summary>Resolves the destination member value.</summary>
    /// <param name="source">The source instance.</param>
    /// <param name="destination">The destination instance.</param>
    /// <param name="sourceMember">The resolved source member value.</param>
    /// <param name="destMember">The current destination member value.</param>
    /// <param name="context">The active resolution context.</param>
    TDestMember Resolve(TSource source, TDestination destination, TSourceMember sourceMember, TDestMember destMember, ResolutionContext context);
}
