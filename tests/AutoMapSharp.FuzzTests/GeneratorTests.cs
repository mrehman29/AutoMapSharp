using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace AutoMapSharp.FuzzTests;

/// <summary>The generator must be deterministic, or a logged seed would not replay the failing graph.</summary>
public class GeneratorTests
{
    [Fact]
    public void SplitMix64_MatchesReferenceSequence()
    {
        // Reference values of splitmix64 (Vigna) for seed 0 and seed 42.
        var zero = new SplitMix64(0);
        Assert.Equal(0xE220A8397B1DCDAFUL, zero.NextULong());
        Assert.Equal(0x6E789E6AA1B965F4UL, zero.NextULong());

        var fortyTwo = new SplitMix64(42);
        Assert.Equal(13679457532755275413UL, fortyTwo.NextULong());
        Assert.Equal(2949826092126892291UL, fortyTwo.NextULong());
    }

    [Fact]
    public void SameSeed_GivesSameGraph()
    {
        for (long seed = 1; seed <= 500; seed++)
        {
            Assert.Equal(Signature(GraphGenerator.Generate(seed)), Signature(GraphGenerator.Generate(seed)));
        }
    }

    [Fact]
    public void Seeds_CoverEveryShape()
    {
        var kinds = Enumerable.Range(1, 500).Select(seed => GraphGenerator.Generate(seed).Shape.Kind).ToHashSet();
        Assert.Equal(System.Enum.GetValues(typeof(GraphKind)).Length, kinds.Count);
    }

    [Fact]
    public void Chain_HasRequestedLength()
    {
        var head = GraphGenerator.BuildChain(50_000);
        var length = 0;
        for (var n = head; n != null; n = n.Next) Assert.Equal(length++, n.Id);
        Assert.Equal(50_000, length);
    }

    [Fact]
    public void Comparer_DetectsLostIdentity()
    {
        var shared = new FuzzNode { Id = 1 };
        var root = new FuzzNode { Id = 0, Next = shared, Parent = shared };
        var good = new FuzzNodeDto { Id = 0, Children = new(), Peers = new() };
        good.Next = good.Parent = new FuzzNodeDto { Id = 1, Children = new(), Peers = new() };
        Assert.Null(GraphComparer.CheckIsomorphic(new[] { root }, new[] { good }));

        var bad = new FuzzNodeDto
        {
            Id = 0, Children = new(), Peers = new(),
            Next = new FuzzNodeDto { Id = 1, Children = new(), Peers = new() },
            Parent = new FuzzNodeDto { Id = 1, Children = new(), Peers = new() },
        };
        Assert.Contains("identity lost", GraphComparer.CheckIsomorphic(new[] { root }, new[] { bad }));
    }

    [Fact]
    public void Comparer_ChecksDepthLimit()
    {
        var root = new FuzzNode { Id = 0 };
        root.Next = root;
        var cut = new FuzzNodeDto { Id = 0, Children = new(), Peers = new(), Next = new FuzzNodeDto { Id = 0, Children = new(), Peers = new() } };
        Assert.Null(GraphComparer.CheckUnfolded(root, cut, 2, out var depth));
        Assert.Equal(2, depth);
        Assert.NotNull(GraphComparer.CheckUnfolded(root, cut, 1, out _));
    }

    /// <summary>A text form of the whole graph: ids, names and every edge, with null and empty collections told apart.</summary>
    internal static string Signature(FuzzGraph graph)
    {
        var index = new Dictionary<FuzzNode, int>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        for (var i = 0; i < graph.Nodes.Count; i++) index[graph.Nodes[i]] = i;
        string Ref(FuzzNode? n) => n is null ? "-" : index[n].ToString(System.Globalization.CultureInfo.InvariantCulture);
        string List(List<FuzzNode>? l) => l is null ? "null" : "[" + string.Join(",", l.Select(Ref)) + "]";

        var text = new StringBuilder(graph.Shape.ToString()).Append('|');
        foreach (var n in graph.Nodes)
        {
            text.Append(n.Id).Append(':').Append(n.Name ?? "null").Append(':').Append(Ref(n.Next)).Append(':').Append(Ref(n.Parent))
                .Append(':').Append(List(n.Children)).Append(':').Append(List(n.Peers)).Append(';');
        }

        return text.ToString();
    }
}
