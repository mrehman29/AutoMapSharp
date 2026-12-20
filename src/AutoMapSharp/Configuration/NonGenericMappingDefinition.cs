using System;
using System.Linq;
using System.Reflection;
using AutoMapSharp.Exceptions;

namespace AutoMapSharp.Configuration;

/// <summary>
/// Options for a member of a map defined with <c>DefineMap(Type, Type)</c>.
/// </summary>
public interface IMemberOptions
{
    /// <summary>
    /// Skips the member.
    /// </summary>
    IMemberOptions Skip();

    /// <summary>
    /// Reads the member from the source member with the given name.
    /// </summary>
    IMemberOptions MapSource(string sourceMemberName);

    /// <summary>
    /// Assigns a constant value.
    /// </summary>
    /// <exception cref="AutoMapSharp.Exceptions.AutoMapSharpConfigurationException">
    /// <paramref name="value"/> is null and the destination member is a non-nullable value type.
    /// </exception>
    IMemberOptions UseValue(object? value);

    /// <summary>
    /// Maps the member only when the condition on the source object returns true.
    /// </summary>
    IMemberOptions If(Func<object, bool> condition);

    /// <summary>
    /// Maps the member only when the condition on the source and destination objects returns true.
    /// </summary>
    IMemberOptions If(Func<object, object, bool> condition);

    /// <summary>
    /// Maps the member only when the condition, which also receives the resolved source member value, returns true.
    /// </summary>
    IMemberOptions If(Func<object, object, object?, bool> condition);

    /// <summary>
    /// Maps the member only when the condition, which also receives the resolved source value and the current destination value, returns true.
    /// </summary>
    IMemberOptions If(Func<object, object, object?, object?, bool> condition);

    /// <summary>
    /// Evaluates the condition on the source object before the value is resolved; the member is mapped only when it returns true.
    /// </summary>
    IMemberOptions PreCondition(Func<object, bool> condition);

    /// <summary>
    /// Evaluates the condition on the source and destination objects before the value is resolved; the member is mapped only when it returns true.
    /// </summary>
    IMemberOptions PreCondition(Func<object, object, bool> condition);

    /// <summary>
    /// Uses <paramref name="fallbackValue"/> when the resolved source value is null.
    /// </summary>
    IMemberOptions Fallback(object? fallbackValue);

    /// <summary>
    /// Keeps and maps into the existing destination member value instead of replacing it.
    /// </summary>
    IMemberOptions UseDestinationValue();

    /// <summary>
    /// Always replaces the destination member value, even when an existing value is present.
    /// </summary>
    IMemberOptions DoNotUseDestinationValue();
}

/// <summary>
/// Fluent builder for a map defined with types known at run time, including open generic types.
/// </summary>
public interface IMappingDefinition
{
    /// <summary>
    /// Configures a destination member by name.
    /// </summary>
    IMappingDefinition ForProperty(string destinationMember, Action<IMemberOptions> options);

    /// <summary>
    /// Creates the reverse map.
    /// </summary>
    IMappingDefinition ReverseMap();

    /// <summary>
    /// Uses a type converter. For an open generic map it may be an open generic type, closed with the map's type arguments.
    /// </summary>
    IMappingDefinition ConvertUsing(Type converterType);

    /// <summary>
    /// Includes a derived pair for polymorphic dispatch.
    /// </summary>
    IMappingDefinition Include(Type derivedSource, Type derivedDestination);

    /// <summary>
    /// Inherits the configuration of a base pair.
    /// </summary>
    IMappingDefinition IncludeBase(Type baseSource, Type baseDestination);

    /// <summary>
    /// Sets the maximum recursion depth.
    /// </summary>
    IMappingDefinition MaxDepth(int depth);

    /// <summary>
    /// Enables reference preservation.
    /// </summary>
    IMappingDefinition PreserveReferences(bool preserve = true);

    /// <summary>
    /// Chooses which members configuration validation checks.
    /// </summary>
    IMappingDefinition ValidateMembers(MemberList memberList);

    /// <summary>
    /// Sets whether null source collections map to null rather than empty collections.
    /// </summary>
    IMappingDefinition AllowNullCollections(bool allow = true);

    /// <summary>
    /// Runs an action before members are mapped. It receives the source and destination objects.
    /// </summary>
    IMappingDefinition BeforeMap(Action<object, object> callback);

    /// <summary>
    /// Runs an action before members are mapped. It receives the source and destination objects and the resolution context.
    /// </summary>
    IMappingDefinition BeforeMap(Action<object, object, ResolutionContext> callback);

    /// <summary>
    /// Runs an action after members are mapped. It receives the source and destination objects.
    /// </summary>
    IMappingDefinition AfterMap(Action<object, object> callback);

    /// <summary>
    /// Runs an action after members are mapped. It receives the source and destination objects and the resolution context.
    /// </summary>
    IMappingDefinition AfterMap(Action<object, object, ResolutionContext> callback);
}

internal sealed class MemberOptions : IMemberOptions
{
    private readonly PropertyRule _rule;

    public MemberOptions(PropertyRule rule)
    {
        _rule = rule;
    }

    public IMemberOptions Skip()
    {
        _rule.IsIgnored = true;
        return this;
    }

    public IMemberOptions MapSource(string sourceMemberName)
    {
        if (string.IsNullOrEmpty(sourceMemberName)) throw new ArgumentException("A source member name is required.", nameof(sourceMemberName));
        _rule.SourceMemberName = sourceMemberName;
        return this;
    }

    public IMemberOptions UseValue(object? value)
    {
        _rule.ConstantValue = value;
        _rule.HasConstantValue = true;
        return this;
    }

    public IMemberOptions If(Func<object, bool> condition)
    {
        if (condition == null) throw new ArgumentNullException(nameof(condition));
        _rule.Condition = new Func<object, object, bool>((src, _) => condition(src));
        return this;
    }

    public IMemberOptions If(Func<object, object, bool> condition)
    {
        _rule.Condition = condition ?? throw new ArgumentNullException(nameof(condition));
        return this;
    }

    public IMemberOptions If(Func<object, object, object?, bool> condition)
    {
        _rule.ValueCondition = condition ?? throw new ArgumentNullException(nameof(condition));
        return this;
    }

    public IMemberOptions If(Func<object, object, object?, object?, bool> condition)
    {
        _rule.ValueCondition = condition ?? throw new ArgumentNullException(nameof(condition));
        return this;
    }

    public IMemberOptions PreCondition(Func<object, bool> condition) => If(condition);

    public IMemberOptions PreCondition(Func<object, object, bool> condition) => If(condition);

    public IMemberOptions Fallback(object? fallbackValue)
    {
        _rule.FallbackValue = fallbackValue;
        _rule.HasFallbackValue = true;
        return this;
    }

    public IMemberOptions UseDestinationValue()
    {
        _rule.UseDestinationValue = true;
        return this;
    }

    public IMemberOptions DoNotUseDestinationValue()
    {
        _rule.UseDestinationValue = false;
        return this;
    }
}

internal sealed class NonGenericMappingDefinition : IMappingDefinition
{
    private readonly TypeMappingDescriptor _descriptor;
    private readonly MappingModule _module;
    private readonly bool _isFrozen;

    public NonGenericMappingDefinition(TypeMappingDescriptor descriptor, MappingModule module, bool isFrozen = false)
    {
        _descriptor = descriptor;
        _module = module;
        _isFrozen = isFrozen;
    }

    public IMappingDefinition ForProperty(string destinationMember, Action<IMemberOptions> options)
    {
        if (options == null) throw new ArgumentNullException(nameof(options));
        var member = (MemberInfo?)_descriptor.DestinationType.GetProperty(destinationMember, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                     ?? _descriptor.DestinationType.GetField(destinationMember, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                     ?? throw new AutoMapSharpConfigurationException(
                         $"Type '{_descriptor.DestinationType.FullName}' has no public property or field named '{destinationMember}'.");

        if (!_descriptor.Rules.TryGetValue(member.Name, out var rule))
        {
            rule = new PropertyRule(member);
            _descriptor.Rules[member.Name] = rule;
        }

        options(new MemberOptions(rule));
        return this;
    }

    public IMappingDefinition ReverseMap()
    {
        if (_isFrozen)
        {
            throw new AutoMapSharpConfigurationException(
                "ReverseMap() cannot be called inside ForAllMaps because the engine configuration is already frozen and new maps cannot be registered.");
        }

        return _module.CreateReverseMap(_descriptor);
    }

    public IMappingDefinition ConvertUsing(Type converterType)
    {
        _descriptor.CustomConverterType = converterType ?? throw new ArgumentNullException(nameof(converterType));
        return this;
    }

    public IMappingDefinition Include(Type derivedSource, Type derivedDestination)
    {
        if (!_descriptor.SourceType.IsAssignableFrom(derivedSource) || !_descriptor.DestinationType.IsAssignableFrom(derivedDestination))
        {
            throw new AutoMapSharpConfigurationException(
                $"Include({derivedSource.Name}, {derivedDestination.Name}) must name types derived from {_descriptor.SourceType.Name} and {_descriptor.DestinationType.Name}.");
        }

        _descriptor.DerivedTypes.Add((derivedSource, derivedDestination));
        return this;
    }

    public IMappingDefinition IncludeBase(Type baseSource, Type baseDestination)
    {
        var key = (baseSource, baseDestination);
        if (!_descriptor.BaseTypes.Contains(key)) _descriptor.BaseTypes.Add(key);
        return this;
    }

    public IMappingDefinition MaxDepth(int depth)
    {
        if (depth < 1) throw new ArgumentOutOfRangeException(nameof(depth), "Depth must be greater than or equal to 1.");
        _descriptor.MaxDepth = depth;
        return this;
    }

    public IMappingDefinition PreserveReferences(bool preserve = true)
    {
        _descriptor.PreserveReferences = preserve;
        return this;
    }

    public IMappingDefinition ValidateMembers(MemberList memberList)
    {
        _descriptor.MemberListToValidate = memberList;
        return this;
    }

    public IMappingDefinition AllowNullCollections(bool allow = true)
    {
        _descriptor.AllowNullCollections = allow;
        return this;
    }

    public IMappingDefinition BeforeMap(Action<object, object> callback)
    {
        if (callback == null) throw new ArgumentNullException(nameof(callback));
        _descriptor.BeforeActions.Add(new Action<object, object, ResolutionContext>((s, d, _) => callback(s, d)));
        return this;
    }

    public IMappingDefinition BeforeMap(Action<object, object, ResolutionContext> callback)
    {
        _descriptor.BeforeActions.Add(callback ?? throw new ArgumentNullException(nameof(callback)));
        return this;
    }

    public IMappingDefinition AfterMap(Action<object, object> callback)
    {
        if (callback == null) throw new ArgumentNullException(nameof(callback));
        _descriptor.AfterActions.Add(new Action<object, object, ResolutionContext>((s, d, _) => callback(s, d)));
        return this;
    }

    public IMappingDefinition AfterMap(Action<object, object, ResolutionContext> callback)
    {
        _descriptor.AfterActions.Add(callback ?? throw new ArgumentNullException(nameof(callback)));
        return this;
    }
}
