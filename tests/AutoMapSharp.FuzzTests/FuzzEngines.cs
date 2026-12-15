using System;
using System.Collections.Concurrent;

namespace AutoMapSharp.FuzzTests;

/// <summary>Engines shared by every case, as an application would share one: plans are built once and reused.</summary>
public static class FuzzEngines
{
    private static readonly Lazy<MapEngine> PreserveEngine = new(() => new MapEngine(new PreserveReferencesModule()));
    private static readonly Lazy<MapEngine> UnconfiguredEngine = new(() => new MapEngine(new UnconfiguredModule()));
    private static readonly ConcurrentDictionary<int, MapEngine> MaxDepthEngines = new();

    public static MapEngine Preserve => PreserveEngine.Value;

    public static MapEngine Unconfigured => UnconfiguredEngine.Value;

    public static MapEngine MaxDepth(int depth) => MaxDepthEngines.GetOrAdd(depth, d => new MapEngine(new MaxDepthModule(d)));
}
