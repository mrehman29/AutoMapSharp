namespace AutoMapSharp.FuzzTests;

/// <summary>Reference preservation: cycles and shared references keep their identity.</summary>
public sealed class PreserveReferencesModule : MappingModule
{
    public PreserveReferencesModule() => DefineMap<FuzzNode, FuzzNodeDto>().PreserveReferences();
}

/// <summary>A depth limit without reference preservation: each path is unfolded up to the limit.</summary>
public sealed class MaxDepthModule : MappingModule
{
    public MaxDepthModule(int depth) => DefineMap<FuzzNode, FuzzNodeDto>().MaxDepth(depth);
}

/// <summary>No cycle handling at all. Safe only for acyclic graphs (AMS003 is suppressed for it on purpose).</summary>
public sealed class UnconfiguredModule : MappingModule
{
    public UnconfiguredModule() => DefineMap<FuzzNode, FuzzNodeDto>();
}
