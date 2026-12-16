using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace AutoMapSharp.FuzzTests;

/// <summary>
/// Maps random graphs with cycles and shared references and checks invariants. Case <c>i</c> uses seed
/// <c>FUZZ_SEED + i</c>; every failure message carries the replay command.
/// </summary>
public class RecursiveMappingFuzzTests
{
    /// <summary>Above this many destination nodes a depth-limited unfolding is cut to a smaller limit, to keep cases fast.</summary>
    private const long MaxUnfoldedNodes = 200_000;

    private readonly ITestOutputHelper _output;

    public RecursiveMappingFuzzTests(ITestOutputHelper output) => _output = output;

    public static IEnumerable<object[]> Cases() => FuzzConfig.Cases();

    /// <summary>AC4: with PreserveReferences, every graph maps, and the result is isomorphic to the source with identity kept.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void PreserveReferences_KeepsGraphShapeAndIdentity(int caseIndex)
    {
        RunCase(caseIndex, graph =>
        {
            var engine = FuzzEngines.Preserve;

            // Generic path, from the root.
            var root = engine.Map<FuzzNode, FuzzNodeDto>(graph.Root);
            Check(GraphComparer.CheckIsomorphic(new[] { graph.Root }, new[] { root }), "Map<FuzzNode, FuzzNodeDto>");

            // Non-generic path, from a node picked by the seed.
            var rng = new SplitMix64(FuzzConfig.SeedFor(caseIndex) ^ 0x5DEECE66DL);
            var start = graph.Nodes[rng.NextInt(graph.Nodes.Count)];
            var mapped = (FuzzNodeDto)engine.Map(start, typeof(FuzzNode), typeof(FuzzNodeDto));
            Check(GraphComparer.CheckIsomorphic(new[] { start }, new[] { mapped }), "Map(object, Type, Type)");

            // Collection path: several entry points, possibly repeated, in one call share one identity map.
            var list = Enumerable.Range(0, rng.NextInt(1, 6)).Select(_ => graph.Nodes[rng.NextInt(graph.Nodes.Count)]).ToList();
            var mappedList = engine.Map<List<FuzzNode>, List<FuzzNodeDto>>(list);
            Check(GraphComparer.CheckIsomorphic(list, mappedList), "Map<List<FuzzNode>, List<FuzzNodeDto>>");
        });
    }

    /// <summary>
    /// AC5: with MaxDepth(n) and no reference preservation, every graph maps (cycles included) and the result is the
    /// source unfolded to exactly n levels: nothing deeper than n, nothing missing above it.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void MaxDepth_CutsUnfoldingAtLimit(int caseIndex)
    {
        RunCase(caseIndex, graph =>
        {
            var rng = new SplitMix64(FuzzConfig.SeedFor(caseIndex) ^ 0x2545F4914F6CDD1DL);
            var limit = rng.NextInt(1, 6);
            while (limit > 1 && GraphComparer.UnfoldedSize(graph.Root, limit, MaxUnfoldedNodes) < 0) limit--;
            _output.WriteLine($"MaxDepth({limit})");

            var result = FuzzEngines.MaxDepth(limit).Map<FuzzNode, FuzzNodeDto>(graph.Root);
            Check(GraphComparer.CheckUnfolded(graph.Root, result, limit, out var mappedDepth), $"MaxDepth({limit})");
            Assert.True(mappedDepth <= limit, $"mapped depth {mappedDepth} > MaxDepth({limit})");

            var mappedList = FuzzEngines.MaxDepth(limit).Map<List<FuzzNode>, List<FuzzNodeDto>>(new List<FuzzNode> { graph.Root });
            Check(GraphComparer.CheckUnfolded(graph.Root, mappedList.Single(), limit, out _), $"MaxDepth({limit}) via List");
        });
    }

    /// <summary>
    /// Baseline with no cycle handling: an acyclic graph (shared nodes allowed) maps to its full unfolding.
    /// Cyclic graphs are skipped: without MaxDepth or PreserveReferences they recurse without end by design (AMS003).
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void Unconfigured_MapsAcyclicGraphs(int caseIndex)
    {
        RunCase(caseIndex, graph =>
        {
            if (HasCycle(graph.Root) || GraphComparer.UnfoldedSize(graph.Root, int.MaxValue, MaxUnfoldedNodes) < 0)
            {
                _output.WriteLine("skipped: cyclic or too large to unfold");
                return;
            }

            var result = FuzzEngines.Unconfigured.Map<FuzzNode, FuzzNodeDto>(graph.Root);
            Check(GraphComparer.CheckUnfolded(graph.Root, result, int.MaxValue, out _), "unconfigured");
        });
    }

    private void RunCase(int caseIndex, Action<FuzzGraph> body, [System.Runtime.CompilerServices.CallerMemberName] string testName = "")
    {
        if (FuzzRunner.AbandonedThreads > 0)
        {
            // A hung case is still running on an abandoned thread. Stop instead of producing results it may disturb.
            _output.WriteLine($"skipped: {FuzzRunner.AbandonedThreads} earlier case(s) hung in this process; see the HANG failure");
            return;
        }

        if (FuzzConfig.OutOfTime)
        {
            _output.WriteLine($"skipped: FUZZ_DURATION_SECONDS={FuzzConfig.DurationSeconds} used up");
            return;
        }

        var graph = GraphGenerator.Generate(FuzzConfig.SeedFor(caseIndex));
        var description = FuzzConfig.Describe(caseIndex, graph.Shape.ToString(), $"{nameof(RecursiveMappingFuzzTests)}.{testName}");
        _output.WriteLine(description);

        bool finished;
        try
        {
            finished = FuzzRunner.TryRun(() => body(graph), FuzzConfig.CaseTimeout);
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            throw new Xunit.Sdk.XunitException($"Unexpected {ex.GetType().FullName}. {description}{Environment.NewLine}{ex}");
        }
        catch (Xunit.Sdk.XunitException ex)
        {
            throw new Xunit.Sdk.XunitException($"{ex.Message}{Environment.NewLine}{description}");
        }

        if (!finished)
        {
            throw new Xunit.Sdk.XunitException(
                $"HANG: the case did not finish within {FuzzConfig.CaseTimeout.TotalSeconds}s. Its thread was abandoned and is still running " +
                $"({FuzzRunner.AbandonedThreads} abandoned so far in this process), so later results in this process may be unreliable: " +
                $"replay this case on its own. {description}");
        }
    }

    private static void Check(string? error, string path)
    {
        if (error != null) throw new Xunit.Sdk.XunitException($"[{path}] {error}");
    }

    /// <summary>Iterative three-colour DFS over every edge.</summary>
    private static bool HasCycle(FuzzNode root)
    {
        var state = new Dictionary<FuzzNode, bool>(ReferenceEqualityComparer.Instance); // false = on the stack, true = done
        var stack = new Stack<(FuzzNode Node, IEnumerator<FuzzNode> Edges)>();
        state[root] = false;
        stack.Push((root, Edges(root).GetEnumerator()));
        while (stack.Count > 0)
        {
            var (node, edges) = stack.Peek();
            if (!edges.MoveNext())
            {
                state[node] = true;
                stack.Pop();
                continue;
            }

            var next = edges.Current;
            if (!state.TryGetValue(next, out var done))
            {
                state[next] = false;
                stack.Push((next, Edges(next).GetEnumerator()));
            }
            else if (!done)
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<FuzzNode> Edges(FuzzNode n)
    {
        if (n.Next != null) yield return n.Next;
        if (n.Parent != null) yield return n.Parent;
        foreach (var c in n.Children ?? Enumerable.Empty<FuzzNode>()) yield return c;
        foreach (var c in n.Peers ?? Enumerable.Empty<FuzzNode>()) yield return c;
    }
}
