using System;
using System.Collections.Generic;
using System.Globalization;

namespace AutoMapSharp.FuzzTests;

public enum GraphKind
{
    SelfLoop,
    TwoCycle,
    Tree,
    Dag,
    RandomDigraph,
    Chain,
    FanOut,
}

/// <summary>The shape parameters of one generated graph. They are printed with every failure.</summary>
public sealed record GraphShape(GraphKind Kind, int NodeCount, int MaxOutDegree, double CycleProbability, double SharedProbability, double NullProbability)
{
    public override string ToString() => string.Format(CultureInfo.InvariantCulture,
        "shape={0} nodes={1} maxOutDegree={2} cycleP={3:0.00} sharedP={4:0.00} nullP={5:0.00}",
        Kind, NodeCount, MaxOutDegree, CycleProbability, SharedProbability, NullProbability);
}

/// <summary>A generated graph: its root, every node in creation order, and the shape that produced it.</summary>
public sealed record FuzzGraph(FuzzNode Root, IReadOnlyList<FuzzNode> Nodes, GraphShape Shape);

/// <summary>
/// Builds <see cref="FuzzNode"/> graphs from a seed. The same seed always gives the same graph: the only source of
/// randomness is <see cref="SplitMix64"/> (no <see cref="Random"/>, time, <see cref="Guid"/> or hash codes).
/// </summary>
public static class GraphGenerator
{
    private static readonly GraphKind[] Kinds = (GraphKind[])Enum.GetValues(typeof(GraphKind));

    /// <summary>Picks a shape from the seed, then builds it.</summary>
    public static FuzzGraph Generate(long seed, int maxNodes = 40)
    {
        var rng = new SplitMix64(seed);
        var kind = Kinds[rng.NextInt(Kinds.Length)];
        var shape = new GraphShape(
            kind,
            NodeCount: kind switch
            {
                GraphKind.SelfLoop => 1,
                GraphKind.TwoCycle => 2,
                _ => rng.NextInt(1, maxNodes),
            },
            MaxOutDegree: rng.NextInt(0, 4),
            CycleProbability: rng.NextDouble(),
            SharedProbability: rng.NextDouble(),
            NullProbability: rng.NextDouble() * 0.5);
        return Build(shape, rng);
    }

    /// <summary>Builds a graph of the given shape, using <paramref name="rng"/> for every choice.</summary>
    public static FuzzGraph Build(GraphShape shape, SplitMix64 rng)
    {
        var nodes = new List<FuzzNode>(shape.NodeCount);
        for (var i = 0; i < shape.NodeCount; i++)
        {
            nodes.Add(new FuzzNode
            {
                Id = i,
                Name = rng.Chance(shape.NullProbability) ? null : "n" + i.ToString(CultureInfo.InvariantCulture),
                // Mix null and empty collections: both must map without errors.
                Children = rng.Chance(shape.NullProbability) ? null : new List<FuzzNode>(),
                Peers = rng.Chance(shape.NullProbability) ? null : new List<FuzzNode>(),
            });
        }

        switch (shape.Kind)
        {
            case GraphKind.SelfLoop:
                nodes[0].Next = nodes[0];
                if (rng.Chance(0.5)) nodes[0].Parent = nodes[0];
                AddTo(nodes[0], Edge.Peer, nodes[0]);
                break;

            case GraphKind.TwoCycle:
                nodes[0].Next = nodes[1];
                nodes[1].Next = nodes[0];
                if (rng.Chance(0.5)) AddTo(nodes[0], Edge.Child, nodes[1]);
                if (rng.Chance(0.5)) nodes[1].Parent = nodes[0];
                break;

            case GraphKind.Tree:
                // Every node but the root hangs under an earlier node, with a Parent back-reference.
                for (var i = 1; i < nodes.Count; i++)
                {
                    var parent = nodes[rng.NextInt(i)];
                    AddTo(parent, Edge.Child, nodes[i]);
                    nodes[i].Parent = parent;
                }

                break;

            case GraphKind.Dag:
                // Edges only point forward, so there are no cycles, but nodes are shared by several parents.
                for (var i = 0; i < nodes.Count - 1; i++)
                {
                    var degree = rng.NextInt(0, shape.MaxOutDegree);
                    for (var e = 0; e < degree; e++)
                    {
                        AddTo(nodes[i], Edge.Child, nodes[rng.NextInt(i + 1, nodes.Count - 1)]);
                    }

                    if (rng.Chance(shape.SharedProbability)) nodes[i].Next = nodes[rng.NextInt(i + 1, nodes.Count - 1)];
                }

                break;

            case GraphKind.RandomDigraph:
                for (var i = 0; i < nodes.Count; i++)
                {
                    var node = nodes[i];
                    node.Next = PickTarget(rng, nodes, i, shape);
                    if (rng.Chance(shape.CycleProbability)) node.Parent = nodes[rng.NextInt(i + 1)];
                    var degree = rng.NextInt(0, shape.MaxOutDegree);
                    for (var e = 0; e < degree; e++)
                    {
                        var target = PickTarget(rng, nodes, i, shape);
                        if (target != null) AddTo(node, Edge.Child, target);
                    }

                    if (rng.Chance(shape.SharedProbability))
                    {
                        AddTo(node, Edge.Peer, nodes[rng.NextInt(nodes.Count)]);
                    }
                }

                break;

            case GraphKind.Chain:
                for (var i = 0; i < nodes.Count - 1; i++)
                {
                    nodes[i].Next = nodes[i + 1];
                    if (rng.Chance(shape.CycleProbability)) nodes[i + 1].Parent = nodes[i];
                }

                if (rng.Chance(shape.CycleProbability)) nodes[^1].Next = nodes[0];
                break;

            case GraphKind.FanOut:
                for (var i = 1; i < nodes.Count; i++)
                {
                    AddTo(nodes[0], Edge.Child, nodes[i]);
                    if (rng.Chance(shape.CycleProbability)) nodes[i].Parent = nodes[0];
                    if (rng.Chance(shape.SharedProbability)) AddTo(nodes[0], Edge.Peer, nodes[i]);
                }

                break;
        }

        return new FuzzGraph(nodes[0], nodes, shape);
    }

    /// <summary>A linear chain of <paramref name="length"/> nodes linked by <see cref="FuzzNode.Next"/>. Built iteratively.</summary>
    public static FuzzNode BuildChain(int length)
    {
        var head = new FuzzNode { Id = 0 };
        var current = head;
        for (var i = 1; i < length; i++)
        {
            var next = new FuzzNode { Id = i };
            current.Next = next;
            current = next;
        }

        return head;
    }

    /// <summary>A forward link, or with probability <see cref="GraphShape.CycleProbability"/> a backward one (a cycle), or null.</summary>
    private static FuzzNode? PickTarget(SplitMix64 rng, List<FuzzNode> nodes, int from, GraphShape shape)
    {
        if (rng.Chance(shape.NullProbability)) return null;
        if (rng.Chance(shape.CycleProbability)) return nodes[rng.NextInt(from + 1)];
        return from + 1 < nodes.Count ? nodes[rng.NextInt(from + 1, nodes.Count - 1)] : null;
    }

    private enum Edge { Child, Peer }

    private static void AddTo(FuzzNode node, Edge edge, FuzzNode target)
    {
        var list = edge == Edge.Child ? node.Children ??= new List<FuzzNode>() : node.Peers ??= new List<FuzzNode>();
        list.Add(target);
    }
}
