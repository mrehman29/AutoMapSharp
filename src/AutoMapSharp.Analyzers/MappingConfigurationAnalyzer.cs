using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using AutoMapSharp.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AutoMapSharp.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class MappingConfigurationAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            DiagnosticDescriptors.UnmappedDestinationProperty,
            DiagnosticDescriptors.IncompatiblePropertyTypes,
            DiagnosticDescriptors.PotentialCircularReference,
            DiagnosticDescriptors.UnmappedSourceMember);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        var methodSymbol = context.SemanticModel.GetSymbolInfo(invocation).Symbol as IMethodSymbol;
        if (methodSymbol == null || methodSymbol.Name != "DefineMap" || methodSymbol.TypeArguments.Length != 2)
        {
            return;
        }

        var sourceType = methodSymbol.TypeArguments[0] as INamedTypeSymbol;
        var destinationType = methodSymbol.TypeArguments[1] as INamedTypeSymbol;
        if (sourceType == null || destinationType == null)
        {
            return;
        }

        var topInvocation = invocation;
        while (topInvocation.Parent is MemberAccessExpressionSyntax mae && mae.Parent is InvocationExpressionSyntax parentInv)
        {
            topInvocation = parentInv;
        }

        var chainedCalls = CollectChainedCalls(topInvocation, invocation, context.SemanticModel);
        var ownChainedCalls = chainedCalls.ToList();
        var moduleClass = invocation.FirstAncestorOrSelf<ClassDeclarationSyntax>();
        if (moduleClass != null)
        {
            foreach (var include in chainedCalls.Where(c => c.MethodName == "IncludeBase" && c.BaseSourceType != null && c.BaseDestinationType != null).ToArray())
            {
                foreach (var baseMap in moduleClass.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    var baseSymbol = context.SemanticModel.GetSymbolInfo(baseMap).Symbol as IMethodSymbol;
                    if (baseSymbol?.Name != "DefineMap" || baseSymbol.TypeArguments.Length != 2 ||
                        !SymbolEqualityComparer.Default.Equals(baseSymbol.TypeArguments[0], include.BaseSourceType) ||
                        !SymbolEqualityComparer.Default.Equals(baseSymbol.TypeArguments[1], include.BaseDestinationType)) continue;
                    var baseTop = baseMap;
                    while (baseTop.Parent is MemberAccessExpressionSyntax baseAccess && baseAccess.Parent is InvocationExpressionSyntax parent) baseTop = parent;
                    chainedCalls.AddRange(CollectChainedCalls(baseTop, baseMap, context.SemanticModel)
                        .Where(c => c.MethodName is "ForProperty" or "ForPath" or "ForCtorParam" or "ForSourceMember" or "MaxDepth" or "PreserveReferences"));
                }
            }
        }

        if (chainedCalls.Any(c => c.MethodName == "ConvertUsing"))
        {
            return;
        }

        bool hasMaxDepth = chainedCalls.Any(c => c.MethodName == "MaxDepth");
        bool hasPreserveReferences = chainedCalls.Any(c => c.MethodName == "PreserveReferences");

        if (!hasMaxDepth && !hasPreserveReferences)
        {
            if (HasSelfReference(sourceType) || HasSelfReference(destinationType))
            {
                var diag = Diagnostic.Create(
                    DiagnosticDescriptors.PotentialCircularReference,
                    invocation.GetLocation(),
                    sourceType.Name,
                    destinationType.Name);
                context.ReportDiagnostic(diag);
            }
        }

        var configuredProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var call in chainedCalls.Where(c => c.MethodName is "ForProperty" or "ForCtorParam" or "ForPath"))
        {
            if (call.DestinationPropertyName != null)
            {
                configuredProperties.Add(call.DestinationPropertyName);
            }
        }

        var memberList = ownChainedCalls.FirstOrDefault(c => c.MethodName == "ValidateMembers")?.MemberListValue ?? 0;
        var validateDestination = memberList == 0;
        var validateSource = memberList == 1;
        var unvalidatedSource = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var consumedSource = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var call in chainedCalls)
        {
            if (call.MethodName == "ForSourceMember" && call.SourceMemberName != null && call.HasDoNotValidate)
                unvalidatedSource.Add(call.SourceMemberName);
            if (call.MethodName is "ForProperty" or "ForPath" or "ForCtorParam")
                consumedSource.UnionWith(call.SourceMemberNames);
        }

        // Dictionary keys are only known at run time.
        if (IsStringObjectDictionary(sourceType) || IsStringObjectDictionary(destinationType))
        {
            return;
        }

        var conventions = ReadModuleConventions(invocation, context.SemanticModel);

        var destProps = GetWritableProperties(destinationType);
        var sourceProps = GetReadableProperties(sourceType);
        var includedTypes = CollectIncludedMemberTypes(invocation, context.SemanticModel);

        var destFields = GetPublicFields(destinationType).Where(f => !f.IsReadOnly && !f.IsConst).ToList();
        foreach (var destinationProperty in destProps.Cast<ISymbol>().Concat(destFields))
        {
            var sourceMemberAttribute = destinationProperty.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "SourceMemberAttribute");
            if (sourceMemberAttribute?.ConstructorArguments.FirstOrDefault().Value is string sourceName)
                consumedSource.Add(sourceName);
        }

        if (!chainedCalls.Any(c => c.MethodName == "ConstructUsing") &&
            !destinationType.InstanceConstructors.Any(c => c.Parameters.Length == 0))
        {
            var constructors = destinationType.InstanceConstructors.Where(c => c.Parameters.Length > 0).OrderByDescending(c => c.Parameters.Length);
            var ctorParamRuleNames = new HashSet<string>(
                chainedCalls.Where(c => c.MethodName == "ForCtorParam" && c.DestinationPropertyName != null)
                            .Select(c => c.DestinationPropertyName!),
                StringComparer.OrdinalIgnoreCase);
            var sourceFields = GetPublicFields(sourceType).ToList();
            foreach (var constructor in constructors)
            {
                if (constructor.Parameters.All(p => p.HasExplicitDefaultValue ||
                                                    ctorParamRuleNames.Contains(p.Name) ||
                                                    sourceProps.Any(s => string.Equals(s.Name, p.Name, StringComparison.OrdinalIgnoreCase)) ||
                                                    sourceFields.Any(s => string.Equals(s.Name, p.Name, StringComparison.OrdinalIgnoreCase))))
                {
                    foreach (var parameter in constructor.Parameters)
                    {
                        var configuredParameter = chainedCalls.FirstOrDefault(c => c.MethodName == "ForCtorParam" &&
                            string.Equals(c.DestinationPropertyName, parameter.Name, StringComparison.OrdinalIgnoreCase));
                        if (configuredParameter?.UsesUseValue == true || configuredParameter?.UsesMapSource == true)
                            continue;

                        var matching = sourceProps.FirstOrDefault(s => string.Equals(s.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));
                        if (matching != null) consumedSource.Add(matching.Name);
                        else
                        {
                            var field = GetPublicFields(sourceType).FirstOrDefault(s => string.Equals(s.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));
                            if (field != null) consumedSource.Add(field.Name);
                        }
                    }
                    break;
                }
            }
        }

        foreach (var destProp in destProps)
        {
            if (configuredProperties.Contains(destProp.Name) ||
                destProp.GetAttributes().Any(a => a.AttributeClass?.Name is "SkipMapAttribute" or "SourceMemberAttribute"))
            {
                continue; // Property is explicitly handled, in the chain or with an attribute
            }

            // Same matching rules as the runtime engine.
            var sourceMatch = FindMatchingSourceMember(sourceType, sourceProps, destProp.Name, conventions);
            var matchingSourceType = sourceMatch.Type;

            string? flattenRoot = null;
            var flattened = matchingSourceType == null && CanFlatten(sourceProps, destProp.Name, out flattenRoot);

            // IncludeMembers: the same matching on each included child, in order, after the source type itself.
            // An argument that could not be read (null) may supply the member, so nothing is reported from there on.
            var includedUnknown = false;
            if (matchingSourceType == null && !flattened)
            {
                foreach (var childType in includedTypes)
                {
                    if (childType == null)
                    {
                        includedUnknown = true;
                        break;
                    }

                    var childProps = GetReadableProperties(childType);
                    var childMatch = FindMatchingSourceMember(childType, childProps, destProp.Name, conventions);
                    matchingSourceType = childMatch.Type;
                    if (matchingSourceType != null || CanFlatten(childProps, destProp.Name, out _))
                    {
                        flattened = matchingSourceType == null;
                        var includeRoot = FindIncludedMemberRoot(invocation, context.SemanticModel, childType);
                        if (includeRoot != null) consumedSource.Add(includeRoot);
                        break;
                    }
                }
            }

            if (includedUnknown)
            {
                continue;
            }

            if (matchingSourceType == null)
            {
                if (flattened)
                {
                    if (validateSource && flattenRoot != null) consumedSource.Add(flattenRoot);
                    continue;
                }

                if (!validateDestination) continue;
                var properties = ImmutableDictionary.CreateRange(new[]
                {
                    new KeyValuePair<string, string?>("PropertyName", destProp.Name)
                });

                var diag = Diagnostic.Create(
                    DiagnosticDescriptors.UnmappedDestinationProperty,
                    invocation.GetLocation(),
                    properties,
                    destProp.Name,
                    destinationType.Name,
                    sourceType.Name);

                context.ReportDiagnostic(diag);
            }
            else
            {
                if (sourceMatch.Name != null) consumedSource.Add(sourceMatch.Name);
                if (!AreTypesCompatible(matchingSourceType, destProp.Type))
                {
                    var diag = Diagnostic.Create(
                        DiagnosticDescriptors.IncompatiblePropertyTypes,
                        invocation.GetLocation(),
                        destProp.Name,
                        matchingSourceType.ToDisplayString(),
                        sourceType.Name,
                        destProp.Type.ToDisplayString(),
                        destinationType.Name);

                    context.ReportDiagnostic(diag);
                }
            }
        }

        foreach (var destField in destFields)
        {
            if (configuredProperties.Contains(destField.Name) ||
                destField.GetAttributes().Any(a => a.AttributeClass?.Name is "SkipMapAttribute" or "SourceMemberAttribute")) continue;
            var sourceMatch = FindMatchingSourceMember(sourceType, sourceProps, destField.Name, conventions);
            if (sourceMatch.Name != null) consumedSource.Add(sourceMatch.Name);
            if (sourceMatch.Type == null)
            {
                if (CanFlatten(sourceProps, destField.Name, out var flattenRoot))
                {
                    if (validateSource) consumedSource.Add(flattenRoot!);
                    continue;
                }
                if (!validateDestination) continue;
                var properties = ImmutableDictionary.CreateRange(new[] { new KeyValuePair<string, string?>("PropertyName", destField.Name) });
                context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.UnmappedDestinationProperty, invocation.GetLocation(), properties,
                    destField.Name, destinationType.Name, sourceType.Name));
            }
            else
            {
                if (!AreTypesCompatible(sourceMatch.Type, destField.Type))
                    context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.IncompatiblePropertyTypes, invocation.GetLocation(), destField.Name,
                        sourceMatch.Type.ToDisplayString(), sourceType.Name, destField.Type.ToDisplayString(), destinationType.Name));
            }
        }

        if (validateSource)
        {
            foreach (var sourceMember in sourceProps.Select(p => (p.Name, p.Type, Skip: p.GetAttributes().Any(a => a.AttributeClass?.Name == "SkipMapAttribute")))
                         .Concat(GetPublicFields(sourceType).Select(f => (f.Name, f.Type, Skip: f.GetAttributes().Any(a => a.AttributeClass?.Name == "SkipMapAttribute")))))
            {
                if (consumedSource.Contains(sourceMember.Name) || unvalidatedSource.Contains(sourceMember.Name) || sourceMember.Skip) continue;
                var props = ImmutableDictionary.CreateRange(new[] { new KeyValuePair<string, string?>("PropertyName", sourceMember.Name) });
                context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.UnmappedSourceMember, invocation.GetLocation(), props,
                    sourceMember.Name, sourceType.Name, destinationType.Name));
            }
        }
    }

    /// <summary>
    /// The module-level naming settings the runtime applies, read from the module's source code.
    /// </summary>
    private sealed class ModuleConventions
    {
        public List<string> Prefixes { get; } = new() { "Get" };
        public List<string> Suffixes { get; } = new();
        public List<string> DestinationPrefixes { get; } = new();
        public List<string> DestinationSuffixes { get; } = new();
        public List<(string Original, string Replacement)> Replacements { get; } = new();
        public bool SnakeCaseSource { get; set; }
        public List<INamedTypeSymbol> ExtensionTypes { get; } = new();
    }

    private static bool IsStringObjectDictionary(INamedTypeSymbol type) =>
        type.AllInterfaces.Concat(type.TypeKind == TypeKind.Interface ? new[] { type } : Array.Empty<INamedTypeSymbol>())
            .Any(i => (i.Name == "IDictionary" || i.Name == "IReadOnlyDictionary") &&
                      i.TypeArguments.Length == 2 &&
                      i.TypeArguments[0].SpecialType == SpecialType.System_String &&
                      i.TypeArguments[1].SpecialType == SpecialType.System_Object);

    private static ModuleConventions ReadModuleConventions(SyntaxNode node, SemanticModel model)
    {
        var conventions = new ModuleConventions();
        var module = node.FirstAncestorOrSelf<ClassDeclarationSyntax>();
        if (module == null) return conventions;

        foreach (var call in module.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var name = call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.Text,
                MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
                _ => null
            };

            var literals = call.ArgumentList.Arguments
                .Select(a => a.Expression)
                .OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

            if (name == "IncludeSourceExtensionMethods" &&
                call.ArgumentList.Arguments.FirstOrDefault()?.Expression is TypeOfExpressionSyntax typeOf &&
                model.SyntaxTree == call.SyntaxTree &&
                model.GetTypeInfo(typeOf.Type).Type is INamedTypeSymbol extensionType)
            {
                conventions.ExtensionTypes.Add(extensionType);
            }

            if (name == "ClearPrefixes") conventions.Prefixes.Clear();
            else if (name == "RecognizePrefixes") conventions.Prefixes.AddRange(literals);
            else if (name == "RecognizeSuffixes") conventions.Suffixes.AddRange(literals);
            else if (name == "RecognizeDestinationPrefixes") conventions.DestinationPrefixes.AddRange(literals);
            else if (name == "RecognizeDestinationSuffixes") conventions.DestinationSuffixes.AddRange(literals);
            else if (name == "ReplaceMemberName")
            {
                var pair = literals.ToList();
                if (pair.Count == 2) conventions.Replacements.Add((pair[0], pair[1]));
            }
        }

        foreach (var assignment in module.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            if (assignment.Left.ToString().EndsWith("SourceNamingConvention", StringComparison.Ordinal) &&
                assignment.Right.ToString().Contains("SnakeCase"))
            {
                conventions.SnakeCaseSource = true;
            }
        }

        return conventions;
    }

    private static (ITypeSymbol? Type, string? Name) FindMatchingSourceMember(INamedTypeSymbol sourceType, List<IPropertySymbol> sourceProps, string destPropName, ModuleConventions conventions)
    {
        var members = sourceProps.Select(p => (p.Name, Type: (ITypeSymbol)p.Type))
            .Concat(GetPublicFields(sourceType).Select(f => (f.Name, Type: f.Type))).ToList();
        string Replace(string name)
        {
            foreach (var (original, replacement) in conventions.Replacements) name = name.Replace(original, replacement);
            return name;
        }
        foreach (var member in members)
            if (string.Equals(Replace(member.Name), destPropName, StringComparison.OrdinalIgnoreCase)) return (member.Type, member.Name);

        var destinationWords = MemberNameMatching.SplitPascal(MemberNameMatching.StripPrefixesAndSuffixes(
            destPropName, conventions.DestinationPrefixes, conventions.DestinationSuffixes));
        foreach (var member in members)
        {
            var stripped = MemberNameMatching.StripPrefixesAndSuffixes(Replace(member.Name), conventions.Prefixes, conventions.Suffixes);
            var sourceWords = conventions.SnakeCaseSource ? MemberNameMatching.SplitSnake(stripped) : MemberNameMatching.SplitPascal(stripped);
            if (MemberNameMatching.WordsMatch(sourceWords, destinationWords)) return (member.Type, member.Name);
        }

        return (FindMatchingSourceMemberType(sourceType, sourceProps, destPropName, conventions), null);
    }

    private static ITypeSymbol? FindMatchingSourceMemberType(INamedTypeSymbol sourceType, List<IPropertySymbol> sourceProps, string destPropName, ModuleConventions conventions)
    {
        var sourceMembers = sourceProps.Select(p => (p.Name, Type: (ITypeSymbol)p.Type))
            .Concat(GetPublicFields(sourceType).Select(f => (f.Name, Type: f.Type)))
            .ToList();

        string Replace(string name)
        {
            foreach (var (original, replacement) in conventions.Replacements) name = name.Replace(original, replacement);
            return name;
        }

        foreach (var member in sourceMembers)
        {
            if (string.Equals(Replace(member.Name), destPropName, StringComparison.OrdinalIgnoreCase)) return member.Type;
        }

        var destinationWords = MemberNameMatching.SplitPascal(
            MemberNameMatching.StripPrefixesAndSuffixes(destPropName, conventions.DestinationPrefixes, conventions.DestinationSuffixes));
        foreach (var member in sourceMembers)
        {
            var stripped = MemberNameMatching.StripPrefixesAndSuffixes(Replace(member.Name), conventions.Prefixes, conventions.Suffixes);
            var words = conventions.SnakeCaseSource ? MemberNameMatching.SplitSnake(stripped) : MemberNameMatching.SplitPascal(stripped);
            if (MemberNameMatching.WordsMatch(words, destinationWords)) return member.Type;
        }

        foreach (var extensionType in conventions.ExtensionTypes)
        {
            foreach (var method in extensionType.GetMembers().OfType<IMethodSymbol>())
            {
                if (!method.IsExtensionMethod || method.Parameters.Length != 1 || method.ReturnsVoid ||
                    !IsSameOrBase(method.Parameters[0].Type, sourceType))
                {
                    continue;
                }

                if (string.Equals(method.Name, destPropName, StringComparison.OrdinalIgnoreCase) ||
                    conventions.Prefixes.Any(prefix => string.Equals(method.Name, prefix + destPropName, StringComparison.OrdinalIgnoreCase)))
                {
                    return method.ReturnType;
                }
            }
        }

        for (var current = sourceType; current != null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            foreach (var method in current.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.IsStatic || method.Parameters.Length != 0 || method.ReturnsVoid || method.MethodKind != MethodKind.Ordinary)
                {
                    continue;
                }

                if (string.Equals(method.Name, destPropName, StringComparison.OrdinalIgnoreCase) ||
                    conventions.Prefixes.Any(prefix => string.Equals(method.Name, prefix + destPropName, StringComparison.OrdinalIgnoreCase)))
                {
                    return method.ReturnType;
                }
            }
        }

        return null;
    }

    private static bool IsSameOrBase(ITypeSymbol candidate, INamedTypeSymbol type)
    {
        for (ITypeSymbol? current = type; current != null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate, current)) return true;
        }

        return type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(candidate, i));
    }

    private static IEnumerable<IFieldSymbol> GetPublicFields(INamedTypeSymbol type)
    {
        for (var current = type; current != null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            foreach (var field in current.GetMembers().OfType<IFieldSymbol>())
            {
                if (field.DeclaredAccessibility == Accessibility.Public && !field.IsStatic && !field.IsImplicitlyDeclared)
                {
                    yield return field;
                }
            }
        }
    }

    private static bool HasSelfReference(INamedTypeSymbol type)
    {
        foreach (var member in type.GetMembers())
        {
            if (member is IPropertySymbol prop &&
                SymbolEqualityComparer.Default.Equals(prop.Type, type))
            {
                return true;
            }
        }
        return false;
    }

    private static bool CanFlatten(List<IPropertySymbol> sourceProps, string destPropName, out string? rootName)
    {
        foreach (var sp in sourceProps)
        {
            if (destPropName.StartsWith(sp.Name, StringComparison.OrdinalIgnoreCase) &&
                destPropName.Length > sp.Name.Length &&
                sp.Type is INamedTypeSymbol childNamedType)
            {
                var remaining = destPropName.Substring(sp.Name.Length);
                var childProps = GetReadableProperties(childNamedType);
                if (childProps.Any(cp => string.Equals(cp.Name, remaining, StringComparison.OrdinalIgnoreCase)))
                {
                    rootName = sp.Name;
                    return true;
                }
                if (CanFlatten(childProps, remaining, out _))
                {
                    rootName = sp.Name;
                    return true;
                }
            }
        }
        rootName = null;
        return false;
    }

    private static bool IsUserComplexType(ITypeSymbol type) =>
        (type.TypeKind == TypeKind.Class || type.TypeKind == TypeKind.Struct) &&
        type.SpecialType == SpecialType.None &&
        type.ContainingNamespace?.ToDisplayString() != "System";

    private static bool AreTypesCompatible(ITypeSymbol sourceType, ITypeSymbol destType)
    {
        if (SymbolEqualityComparer.Default.Equals(sourceType, destType))
        {
            return true;
        }

        var unwrappedSource = (sourceType as INamedTypeSymbol)?.IsGenericType == true &&
                              sourceType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)sourceType).TypeArguments[0]
            : sourceType;

        var unwrappedDest = (destType as INamedTypeSymbol)?.IsGenericType == true &&
                            destType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)destType).TypeArguments[0]
            : destType;

        if (SymbolEqualityComparer.Default.Equals(unwrappedSource, unwrappedDest))
        {
            return true;
        }

        if (unwrappedDest.SpecialType == SpecialType.System_String)
        {
            return true; // Any type can call ToString()
        }

        bool isSourceNumeric = IsNumericType(unwrappedSource);
        bool isDestNumeric = IsNumericType(unwrappedDest);
        if (isSourceNumeric && isDestNumeric)
        {
            return true;
        }

        if ((unwrappedSource.Name == "DateTime" || unwrappedSource.Name == "DateTimeOffset") &&
            (unwrappedDest.Name == "DateTime" || unwrappedDest.Name == "DateTimeOffset"))
        {
            return true;
        }

        if (unwrappedSource.SpecialType == SpecialType.System_String)
        {
            if (unwrappedDest.TypeKind == TypeKind.Enum ||
                unwrappedDest.Name == "Guid" ||
                unwrappedDest.Name == "DateTime" ||
                unwrappedDest.Name == "DateTimeOffset" ||
                unwrappedDest.Name == "DateOnly" ||
                unwrappedDest.Name == "TimeOnly")
            {
                return true;
            }
        }

        if (unwrappedDest.SpecialType == SpecialType.System_String)
        {
            if (unwrappedSource.TypeKind == TypeKind.Enum ||
                unwrappedSource.Name == "Guid" ||
                unwrappedSource.Name == "DateTime" ||
                unwrappedSource.Name == "DateTimeOffset" ||
                unwrappedSource.Name == "DateOnly" ||
                unwrappedSource.Name == "TimeOnly")
            {
                return true;
            }
        }

        // Enum to enum maps by name, with a numeric fallback.
        if (unwrappedSource.TypeKind == TypeKind.Enum && isDestNumeric) return true;
        if (unwrappedDest.TypeKind == TypeKind.Enum && isSourceNumeric) return true;
        if (unwrappedSource.TypeKind == TypeKind.Enum && unwrappedDest.TypeKind == TypeKind.Enum) return true;

        if (IsUserComplexType(unwrappedSource) && IsUserComplexType(unwrappedDest)) return true;

        if (unwrappedSource is INamedTypeSymbol && unwrappedDest is INamedTypeSymbol)
        {
            if (unwrappedSource.TypeKind == TypeKind.Class && unwrappedDest.TypeKind == TypeKind.Class)
            {
                return true;
            }
            if (unwrappedSource.TypeKind == TypeKind.Interface || unwrappedDest.TypeKind == TypeKind.Interface)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNumericType(ITypeSymbol type)
    {
        switch (type.SpecialType)
        {
            case SpecialType.System_Byte:
            case SpecialType.System_SByte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_Decimal:
                return true;
            default:
                return false;
        }
    }

    private static List<IPropertySymbol> GetWritableProperties(INamedTypeSymbol type)
    {
        var list = new List<IPropertySymbol>();
        var current = type;
        while (current != null && current.SpecialType != SpecialType.System_Object)
        {
            foreach (var member in current.GetMembers())
            {
                if (member is IPropertySymbol prop &&
                    !prop.IsStatic &&
                    prop.DeclaredAccessibility == Accessibility.Public &&
                    (prop.SetMethod != null))
                {
                    if (list.All(p => p.Name != prop.Name))
                    {
                        list.Add(prop);
                    }
                }
            }
            current = current.BaseType;
        }
        return list;
    }

    private static List<IPropertySymbol> GetReadableProperties(INamedTypeSymbol type)
    {
        var list = new List<IPropertySymbol>();
        var current = type;
        while (current != null && current.SpecialType != SpecialType.System_Object)
        {
            foreach (var member in current.GetMembers())
            {
                if (member is IPropertySymbol prop &&
                    !prop.IsStatic &&
                    prop.DeclaredAccessibility == Accessibility.Public &&
                    prop.GetMethod != null)
                {
                    if (list.All(p => p.Name != prop.Name))
                    {
                        list.Add(prop);
                    }
                }
            }
            current = current.BaseType;
        }
        return list;
    }

    /// <summary>
    /// The types of the members passed to <c>IncludeMembers</c> on this map, in matching order. An argument that could not be
    /// read is kept in its position as null, so members it might supply are not reported.
    /// </summary>
    private static List<INamedTypeSymbol?> CollectIncludedMemberTypes(InvocationExpressionSyntax defineMap, SemanticModel model)
    {
        var types = new List<INamedTypeSymbol?>();
        SyntaxNode current = defineMap;
        while (current.Parent is MemberAccessExpressionSyntax access && access.Parent is InvocationExpressionSyntax call)
        {
            var name = access.Name.Identifier.ValueText;
            if (name == "ReverseMap")
            {
                break;
            }

            if (name == "IncludeMembers")
            {
                foreach (var argument in call.ArgumentList.Arguments)
                {
                    var expression = argument.Expression;
                    while (expression is ParenthesizedExpressionSyntax parenthesized)
                    {
                        expression = parenthesized.Expression;
                    }

                    var body = expression switch
                    {
                        SimpleLambdaExpressionSyntax simple => simple.Body as ExpressionSyntax,
                        ParenthesizedLambdaExpressionSyntax paren => paren.Body as ExpressionSyntax,
                        _ => null
                    };

                    while (body is CastExpressionSyntax or ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
                    {
                        body = body switch
                        {
                            CastExpressionSyntax cast => cast.Expression,
                            ParenthesizedExpressionSyntax paren => paren.Expression,
                            _ => ((PostfixUnaryExpressionSyntax)body).Operand
                        };
                    }

                    if (body != null && model.SyntaxTree == body.SyntaxTree && model.GetTypeInfo(body).Type is INamedTypeSymbol type)
                    {
                        types.Add(type);
                    }
                    else
                    {
                        types.Add(null);
                    }
                }
            }

            current = call;
        }

        return types;
    }

    private static string? FindIncludedMemberRoot(InvocationExpressionSyntax defineMap, SemanticModel model, INamedTypeSymbol childType)
    {
        SyntaxNode current = defineMap;
        while (current.Parent is MemberAccessExpressionSyntax access && access.Parent is InvocationExpressionSyntax call)
        {
            if (access.Name.Identifier.ValueText == "ReverseMap") break;
            if (access.Name.Identifier.ValueText == "IncludeMembers")
            {
                foreach (var argument in call.ArgumentList.Arguments)
                {
                    var lambda = argument.Expression as LambdaExpressionSyntax;
                    if (lambda == null || !SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(lambda.Body).Type, childType)) continue;
                    var rootName = ExtractRootMemberName(lambda);
                    if (rootName != null) return rootName;
                }
            }
            current = call;
        }
        return null;
    }

    private static List<ChainedCall> CollectChainedCalls(InvocationExpressionSyntax top, InvocationExpressionSyntax root, SemanticModel model)
    {
        var calls = new List<ChainedCall>();
        var current = top;

        while (current != null)
        {
            if (current.Expression is MemberAccessExpressionSyntax mae)
            {
                string methodName = mae.Name.Identifier.ValueText;
                string? destProp = null;

                if (methodName == "ForProperty" && current.ArgumentList.Arguments.Count > 0)
                {
                    var firstArg = current.ArgumentList.Arguments[0].Expression;
                    destProp = ExtractPropertyName(firstArg);
                }
                else if (methodName == "ForCtorParam" && current.ArgumentList.Arguments.Count > 0)
                {
                    destProp = ResolveConstantString(current.ArgumentList.Arguments[0].Expression, model);
                }
                else if (methodName == "ForPath" && current.ArgumentList.Arguments.Count > 0)
                {
                    destProp = ExtractRootMemberName(current.ArgumentList.Arguments[0].Expression);
                }

                var call = new ChainedCall(methodName, destProp);
                if (methodName == "ValidateMembers" && current.ArgumentList.Arguments.Count > 0)
                {
                    var constant = model.GetConstantValue(current.ArgumentList.Arguments[0].Expression);
                    if (constant.HasValue && constant.Value != null)
                        call.MemberListValue = Convert.ToInt32(constant.Value);
                }
                if (methodName == "IncludeBase" && mae.Name is GenericNameSyntax generic && generic.TypeArgumentList.Arguments.Count == 2)
                {
                    call.BaseSourceType = model.GetTypeInfo(generic.TypeArgumentList.Arguments[0]).Type;
                    call.BaseDestinationType = model.GetTypeInfo(generic.TypeArgumentList.Arguments[1]).Type;
                }
                if (methodName == "ForSourceMember" && current.ArgumentList.Arguments.Count > 0)
                {
                    call.SourceMemberName = ExtractPropertyName(current.ArgumentList.Arguments[0].Expression);
                    call.HasDoNotValidate = current.ArgumentList.Arguments.Count > 1 && current.ArgumentList.Arguments[1].Expression.ToString().IndexOf("DoNotValidate", StringComparison.Ordinal) >= 0;
                }
                if (methodName == "ForCtorParam" && current.ArgumentList.Arguments.Count > 1)
                {
                    var options = current.ArgumentList.Arguments[1].Expression;
                    call.UsesUseValue = options.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(i => i.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "UseValue");
                    call.UsesMapSource = options.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(i => i.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "MapSource");
                }
                if (methodName is "ForProperty" or "ForPath" or "ForCtorParam")
                    call.SourceMemberNames.AddRange(current.ArgumentList.Arguments.SelectMany(a => ExtractSourceNames(a.Expression)));
                calls.Add(call);

                if (current == root)
                {
                    break;
                }
                current = mae.Expression as InvocationExpressionSyntax;
            }
            else
            {
                break;
            }
        }

        return calls;
    }

    /// <summary>
    /// The compile-time string value of an argument: a literal, nameof(...), a const field or local, or a constant
    /// concatenation or interpolation. Null when the value is only known at run time.
    /// </summary>
    private static string? ResolveConstantString(ExpressionSyntax expression, SemanticModel model)
    {
        if (expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
            return literal.Token.ValueText.Length > 0 ? literal.Token.ValueText : null;
        if (model.SyntaxTree != expression.SyntaxTree)
            return null; // GetConstantValue throws for a node from another tree.
        var constant = model.GetConstantValue(expression);
        return constant.HasValue && constant.Value is string text && text.Length > 0 ? text : null;
    }

    private static IEnumerable<string> ExtractSourceNames(ExpressionSyntax expression)
    {
        foreach (var call in expression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                     .Where(i => i.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "MapSource"))
        {
            var lambda = call.ArgumentList.Arguments.FirstOrDefault()?.Expression as LambdaExpressionSyntax;
            if (lambda?.Body is not ExpressionSyntax body) continue;
            var parameter = lambda switch
            {
                SimpleLambdaExpressionSyntax simple => simple.Parameter.Identifier.ValueText,
                ParenthesizedLambdaExpressionSyntax paren when paren.ParameterList.Parameters.Count > 0 => paren.ParameterList.Parameters[0].Identifier.ValueText,
                _ => null
            };
            if (parameter == null) continue;
            var accesses = body.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>()
                .Where(m => m.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == parameter)
                .Select(m => m.Name.Identifier.ValueText);
            foreach (var name in accesses) yield return name;
        }
    }

    private static string? ExtractPropertyName(ExpressionSyntax expression)
    {
        if (expression is SimpleLambdaExpressionSyntax simpleLambda)
        {
            return ExtractMemberName(simpleLambda.Body);
        }
        if (expression is ParenthesizedLambdaExpressionSyntax parenLambda)
        {
            return ExtractMemberName(parenLambda.Body);
        }
        return null;
    }

    private static string? ExtractRootMemberName(ExpressionSyntax expression)
    {
        var body = expression switch
        {
            SimpleLambdaExpressionSyntax simple => simple.Body,
            ParenthesizedLambdaExpressionSyntax paren => paren.Body,
            _ => null
        };

        var current = body as ExpressionSyntax;
        while (current is PostfixUnaryExpressionSyntax postfix)
        {
            current = postfix.Operand;
        }

        string? root = null;
        while (current is MemberAccessExpressionSyntax member)
        {
            root = member.Name.Identifier.ValueText;
            current = member.Expression;
            while (current is PostfixUnaryExpressionSyntax inner)
            {
                current = inner.Operand;
            }
        }

        return current is IdentifierNameSyntax ? root : null;
    }

    private static string? ExtractMemberName(CSharpSyntaxNode body)
    {
        if (body is MemberAccessExpressionSyntax mae)
        {
            return mae.Name.Identifier.ValueText;
        }
        return null;
    }

    private class ChainedCall
    {
        public string MethodName { get; }
        public string? DestinationPropertyName { get; }
        public int? MemberListValue { get; set; }
        public string? SourceMemberName { get; set; }
        public bool HasDoNotValidate { get; set; }
        public bool UsesUseValue { get; set; }
        public bool UsesMapSource { get; set; }
        public ITypeSymbol? BaseSourceType { get; set; }
        public ITypeSymbol? BaseDestinationType { get; set; }
        public List<string> SourceMemberNames { get; } = new();

        public ChainedCall(string methodName, string? destProp)
        {
            MethodName = methodName;
            DestinationPropertyName = destProp;
        }
    }
}
