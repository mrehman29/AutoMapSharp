using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using AutoMapSharp.Configuration;
using AutoMapSharp.Exceptions;

namespace AutoMapSharp.Execution;

/// <summary>
/// Owns the compiled plan for one source and destination type pair.
/// </summary>
internal abstract class MapperHolder
{
    public abstract Type SourceType { get; }

    public abstract Type DestinationType { get; }

    public abstract object? MapObject(object? source, object? destination, bool useDestination, ResolutionContext context);

    /// <summary>
    /// Compiles the plan now, if it is not compiled yet.
    /// </summary>
    public abstract void Compile();

    /// <summary>
    /// How this pair is mapped. Set when the plan is first built.
    /// </summary>
    public Generated.MapPlanInfo? PlanInfo { get; protected set; }
}

/// <summary>
/// Owns the compiled plan for <typeparamref name="TSource"/> to <typeparamref name="TDestination"/> and runs the steps
/// around it: polymorphic dispatch, type converters, reference preservation, maximum depth and error wrapping.
/// </summary>
internal sealed class MapperHolder<TSource, TDestination> : MapperHolder
{
    internal static readonly MethodInfo MapMethod = typeof(MapperHolder<TSource, TDestination>).GetMethod(nameof(Map))!;

    private readonly MapEngine _engine;
    private readonly TypeMappingDescriptor? _map;
    private readonly Lazy<Func<TSource, TDestination, bool, ResolutionContext, TDestination>> _plan;
    private readonly Lazy<Func<TSource, ResolutionContext, TDestination>?> _converter;
    private readonly Lazy<MapperHolder?> _selfRedirect;
    private readonly ConcurrentDictionary<Type, MapperHolder?> _dispatch = new();
    private readonly ConcurrentDictionary<(Type Source, Type Destination), MapperHolder?> _destinationDispatch = new();
    private readonly Func<Type, MapperHolder?> _resolveDispatch;
    private readonly Func<(Type Source, Type Destination), MapperHolder?> _resolveDestinationDispatch;
    private static readonly bool DestinationIsReference = !typeof(TDestination).IsValueType;
    private readonly bool _canDispatch;

    public MapperHolder(MapEngine engine, TypeMappingDescriptor? map)
    {
        _engine = engine;
        _map = map;
        _plan = new Lazy<Func<TSource, TDestination, bool, ResolutionContext, TDestination>>(
            () => BuildPlan(engine, map), LazyThreadSafetyMode.ExecutionAndPublication);
        _converter = new Lazy<Func<TSource, ResolutionContext, TDestination>?>(BuildConverter, LazyThreadSafetyMode.ExecutionAndPublication);
        _resolveDispatch = runtimeType => ResolveDispatch(runtimeType, null);
        _resolveDestinationDispatch = key => ResolveDispatch(key.Source, key.Destination);
        _selfRedirect = new Lazy<MapperHolder?>(() => ResolveDispatch(typeof(TSource), null), LazyThreadSafetyMode.ExecutionAndPublication);
        _canDispatch = !typeof(TSource).IsValueType && !typeof(TSource).IsSealed;
    }

    public override Type SourceType => typeof(TSource);

    public override Type DestinationType => typeof(TDestination);

    public TDestination Map(TSource source, TDestination destination, bool useDestination, ResolutionContext context)
    {
        if (source is null)
        {
            return useDestination ? destination : default!;
        }

        MapperHolder? target;
        if (_canDispatch)
        {
            var runtimeType = source.GetType();
            target = runtimeType == typeof(TSource) ? _selfRedirect.Value : _dispatch.GetOrAdd(runtimeType, _resolveDispatch);
        }
        else
        {
            target = _selfRedirect.Value;
        }

        if (target != null && useDestination && DestinationIsReference && destination is not null &&
            !target.DestinationType.IsInstanceOfType(destination))
        {
            // destination is a TDestination here: every caller passes a TDestination-typed value, and MapObject turns other objects into null.
            System.Diagnostics.Debug.Assert(destination is TDestination);

            // An existing destination must be mapped in place: pick the most specific map whose destination type it is.
            var runtimeSource = _canDispatch ? source.GetType() : typeof(TSource);
            target = _destinationDispatch.GetOrAdd((runtimeSource, destination.GetType()), _resolveDestinationDispatch);
        }

        if (target != null)
        {
            return (TDestination)target.MapObject(source, destination, useDestination, context)!;
        }

        try
        {
            var converter = _converter.Value;
            if (converter != null)
            {
                var converted = converter(source, context);
                if (_map!.PreserveReferences && converted is not null)
                {
                    context.RegisterMappedInstance(source, typeof(TDestination), converted);
                }

                return converted;
            }

            if (_map != null && _map.PreserveReferences && context.TryGetMappedInstance(source, typeof(TDestination), out var existing))
            {
                return (TDestination)existing!;
            }

            if (_map?.MaxDepth is int maxDepth)
            {
                var depth = context.IncrementDepth(typeof(TSource), typeof(TDestination));
                try
                {
                    return depth > maxDepth ? default! : _plan.Value(source, destination, useDestination, context);
                }
                finally
                {
                    context.DecrementDepth(typeof(TSource), typeof(TDestination));
                }
            }

            return _plan.Value(source, destination, useDestination, context);
        }
        catch (Exception ex) when (ex is not AutoMapSharpException)
        {
            throw new AutoMapSharpMappingException(
                $"Error occurred while mapping from '{typeof(TSource).FullName}' to '{typeof(TDestination).FullName}': {ex.Message}",
                typeof(TSource), typeof(TDestination), ex);
        }
    }

    public override void Compile() => _ = _plan.Value;

    private Func<TSource, TDestination, bool, ResolutionContext, TDestination> BuildPlan(MapEngine engine, TypeMappingDescriptor? map)
    {
        var runtimeKind = PlanCompiler.Interpreted ? Generated.MapPlanKind.Interpreted : Generated.MapPlanKind.Compiled;
        var generated = Generated.GeneratedMapRegistry.Find<TSource, TDestination>();
        if (generated != null)
        {
            var mismatch = generated.FindMismatch(engine, map);
            if (mismatch == null)
            {
                PlanInfo = new Generated.MapPlanInfo(Generated.MapPlanKind.Generated, null);
                return generated.Bind(map);
            }

            PlanInfo = new Generated.MapPlanInfo(runtimeKind, "generated code was not used because " + mismatch);
        }
        else
        {
            PlanInfo = new Generated.MapPlanInfo(runtimeKind, Generated.GeneratedMapRegistry.Disabled
                ? "generated code is disabled by AUTOMAPSHARP_DISABLE_GENERATED"
                : "the source generator did not emit code for this pair");
        }

#if NETSTANDARD2_0
        return PlanCompiler.Compile(PlanBuilder.Build<TSource, TDestination>(engine, map));
#else
        try
        {
            return PlanCompiler.Compile(PlanBuilder.Build<TSource, TDestination>(engine, map));
        }
        catch (Exception ex) when (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported && ex is not AutoMapSharpException)
        {
            throw new AutoMapSharpConfigurationException(
                $"The map from '{typeof(TSource).FullName}' to '{typeof(TDestination).FullName}' cannot be built on this platform, which does not support dynamic code, " +
                $"for example Native AOT. Only maps emitted by the AutoMapSharp source generator are supported there, and {PlanInfo!.Reason}. " +
                "See the AMS100 build messages for why a map is not generated.", ex);
        }
#endif
    }

    public override object? MapObject(object? source, object? destination, bool useDestination, ResolutionContext context)
    {
        if (source == null)
        {
            return useDestination ? destination : null;
        }

        var typedDestination = destination is TDestination d ? d : default!;
        return Map((TSource)source!, typedDestination, useDestination && destination != null, context);
    }

    private MapperHolder? ResolveDispatch(Type runtimeType, Type? existingDestination)
    {
        var config = _engine.Configuration;

        bool Fits(Type candidateDestination) => existingDestination == null || candidateDestination.IsAssignableFrom(existingDestination);

        if (runtimeType != typeof(TSource))
        {
            if (_map != null)
            {
                var matches = new List<(Type Source, Type Destination)>();
                foreach (var pair in _map.IncludedDerivedTypes)
                {
                    if (pair.DerivedSource.IsAssignableFrom(runtimeType) && typeof(TDestination).IsAssignableFrom(pair.DerivedDestination) && Fits(pair.DerivedDestination))
                    {
                        matches.Add((pair.DerivedSource, pair.DerivedDestination));
                    }
                }

                if (MostSpecific(matches) is { } match) return _engine.GetHolder(match.Source, match.Destination);
            }

            if (Fits(typeof(TDestination)) && config.Contains(runtimeType, typeof(TDestination)))
            {
                return _engine.GetHolder(runtimeType, typeof(TDestination));
            }

            if (_map?.IncludeAllDerivedTypes == true)
            {
                var candidates = config.Maps
                    .Where(m => m.SourceType != typeof(TSource) &&
                                m.SourceType.IsAssignableFrom(runtimeType) &&
                                typeof(TDestination).IsAssignableFrom(m.DestinationType) &&
                                !m.DestinationType.IsAbstract && !m.DestinationType.IsInterface && Fits(m.DestinationType))
                    .Select(m => (m.SourceType, m.DestinationType))
                    .ToList();
                if (MostSpecific(candidates) is { } closest)
                {
                    return _engine.GetHolder(closest.Source, closest.Destination);
                }
            }
        }

        if (_map?.AsType is { } asType && Fits(asType))
        {
            return _engine.GetHolder(typeof(TSource), asType);
        }

        if (_map == null || typeof(TDestination).IsAbstract || typeof(TDestination).IsInterface)
        {
            var candidate = config.Maps.FirstOrDefault(m =>
                m.SourceType.IsAssignableFrom(runtimeType) &&
                typeof(TDestination).IsAssignableFrom(m.DestinationType) &&
                !m.DestinationType.IsAbstract &&
                !m.DestinationType.IsInterface &&
                Fits(m.DestinationType) &&
                !(m.SourceType == typeof(TSource) && m.DestinationType == typeof(TDestination)));

            if (candidate != null)
            {
                return _engine.GetHolder(candidate.SourceType, candidate.DestinationType);
            }
        }

        return null;
    }

    private static int Depth(Type type)
    {
        var depth = 0;
        for (var current = type.BaseType; current != null; current = current.BaseType) depth++;
        return depth;
    }

    /// <summary>
    /// The most specific pair: a strictly more derived source (classes or interfaces) wins first, then the deeper source class,
    /// then a strictly more derived destination, then the deeper destination class; remaining ties keep registration order.
    /// </summary>
    private static (Type Source, Type Destination)? MostSpecific(List<(Type Source, Type Destination)> matches)
    {
        if (matches.Count <= 1) return matches.Count == 0 ? null : matches[0];
        IEnumerable<(Type Source, Type Destination)> set = matches;
        set = set.Where(p => !matches.Any(q => q.Source != p.Source && p.Source.IsAssignableFrom(q.Source))).ToList();
        var maxSource = set.Max(p => Depth(p.Source));
        set = set.Where(p => Depth(p.Source) == maxSource).ToList();
        var remaining = set.ToList();
        set = remaining.Where(p => !remaining.Any(q => q.Destination != p.Destination && p.Destination.IsAssignableFrom(q.Destination))).ToList();
        var maxDestination = set.Max(p => Depth(p.Destination));
        return set.First(p => Depth(p.Destination) == maxDestination);
    }

    private Func<TSource, ResolutionContext, TDestination>? BuildConverter()
    {
        if (_map == null)
        {
            return null;
        }

        if (_map.CustomConverter is Func<TSource, ResolutionContext, TDestination> function)
        {
            return function;
        }

        if (_map.CustomConverterType is not { } converterType)
        {
            return null;
        }

        var converterInterface = converterType.GetInterfaces().FirstOrDefault(i =>
            i.IsGenericType &&
            i.GetGenericTypeDefinition() == typeof(ITypeConverter<,>) &&
            i.GetGenericArguments()[0].IsAssignableFrom(typeof(TSource)) &&
            typeof(TDestination).IsAssignableFrom(i.GetGenericArguments()[1]))
            ?? throw new AutoMapSharpConfigurationException(
                $"Converter type '{converterType.FullName}' does not implement ITypeConverter<{typeof(TSource).Name}, {typeof(TDestination).Name}>.");

        var factory = new InstanceFactory(converterType);
        var source = Expression.Parameter(typeof(TSource), "source");
        var context = Expression.Parameter(typeof(ResolutionContext), "context");
        var instance = Expression.Convert(factory.CreateExpression(context), converterInterface);
        var call = Expression.Call(instance, converterInterface.GetMethod("Convert")!, source, context);
        return PlanCompiler.Compile(Expression.Lambda<Func<TSource, ResolutionContext, TDestination>>(Expression.Convert(call, typeof(TDestination)), source, context));
    }
}

/// <summary>
/// Creates resolver and converter instances: from the service provider when one is registered there,
/// otherwise with a compiled call to the parameterless constructor.
/// </summary>
internal sealed class InstanceFactory
{
    private static readonly MethodInfo CreateMethod = typeof(InstanceFactory).GetMethod(nameof(Create))!;

    private readonly Type _type;
    private readonly Func<object>? _construct;
    private readonly ConstructorInfo[] _constructors;

    public InstanceFactory(Type type)
    {
        _type = type;
        _constructors = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).ToArray();
        var ctor = type.GetConstructor(Type.EmptyTypes);
        if (ctor != null)
        {
            _construct = PlanCompiler.Compile(Expression.Lambda<Func<object>>(Expression.Convert(Expression.New(ctor), typeof(object))));
        }
    }

    public Expression CreateExpression(Expression context) => Expression.Call(Expression.Constant(this), CreateMethod, context);

    public object Create(ResolutionContext context)
    {
        var fromServices = context.ServiceProvider?.GetService(_type);
        if (fromServices != null)
        {
            return fromServices;
        }

        if (_construct != null)
        {
            return _construct();
        }

        if (context.ServiceProvider is { } services)
        {
            foreach (var ctor in _constructors)
            {
                var parameters = ctor.GetParameters();
                var arguments = new object?[parameters.Length];
                var resolved = true;
                for (int i = 0; i < parameters.Length && resolved; i++)
                {
                    arguments[i] = services.GetService(parameters[i].ParameterType);
                    resolved = arguments[i] != null || parameters[i].HasDefaultValue;
                    if (arguments[i] == null && parameters[i].HasDefaultValue)
                    {
                        arguments[i] = parameters[i].DefaultValue;
                    }
                }

                if (resolved)
                {
                    return ctor.Invoke(arguments);
                }
            }
        }

        throw new AutoMapSharpConfigurationException(
            $"Cannot create '{_type.FullName}'. Register it or its constructor dependencies in the service provider passed to the engine, " +
            "or give it a public parameterless constructor.");
    }
}
