using Microsoft.CodeAnalysis;

namespace AutoMapSharp.Analyzers;

public static class DiagnosticDescriptors
{
    private const string UsageCategory = "Usage";
    private const string DesignCategory = "Design";
    private const string HelpLinkBase = "https://github.com/mrehman29/AutoMapSharp/blob/main/docs/features/roslyn-analyzers-and-diagnostics.md";

    public static readonly DiagnosticDescriptor UnmappedDestinationProperty = new(
        id: "AMS001",
        title: "Unmapped destination property",
        messageFormat: "Destination property '{0}' on type '{1}' is not mapped from source '{2}' and is not configured with Skip()",
        category: UsageCategory,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "All destination properties should be explicitly mapped or skipped to avoid unexpected default values.",
        helpLinkUri: HelpLinkBase + "#ams001-unmapped-destination-property");

    public static readonly DiagnosticDescriptor IncompatiblePropertyTypes = new(
        id: "AMS002",
        title: "Incompatible property types",
        messageFormat: "Property '{0}' type '{1}' on source '{2}' is incompatible with destination property type '{3}' on '{4}'",
        category: UsageCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Source and destination property types must be compatible or explicitly converted.",
        helpLinkUri: HelpLinkBase + "#ams002-incompatible-property-types");

    public static readonly DiagnosticDescriptor PotentialCircularReference = new(
        id: "AMS003",
        title: "Potential circular reference detected",
        messageFormat: "Type '{0}' contains a recursive/circular reference to itself or '{1}', but neither MaxDepth() nor PreserveReferences() is configured",
        category: DesignCategory,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Self-referencing or cyclic relational object graphs require MaxDepth or PreserveReferences to avoid recursion.",
        helpLinkUri: HelpLinkBase + "#ams003-potential-circular-reference");

    public static readonly DiagnosticDescriptor UnmappedSourceMember = new(
        id: "AMS004",
        title: "Unmapped source member",
        messageFormat: "Source member '{0}' on type '{1}' is not mapped to destination '{2}' and is not configured with ForSourceMember(..., DoNotValidate())",
        category: UsageCategory,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "When MemberList.Source validation is enabled, all source members should be mapped or explicitly excluded with DoNotValidate().",
        helpLinkUri: HelpLinkBase + "#ams004-unmapped-source-member");
}
