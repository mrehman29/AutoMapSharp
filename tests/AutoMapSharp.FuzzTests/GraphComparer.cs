using System;
using System.Collections.Generic;

namespace AutoMapSharp.FuzzTests;

/// <summary>
/// Checks mapped graphs against their source. Every walk is iterative with a visited set, so the checker cannot
/// overflow the stack or loop on a cycle itself.
/// </summary>
public static class GraphComparer
{
    /// <summary>
    /// With reference preservation the destination must be isomorphic to the source: one destination node per source
    /// node (shared stays shared, a self-cycle stays a self-cycle), with the same values and edges.
    /// Returns null when it holds, or what is wrong.
    /// </summary>
    public static string? CheckIsomorphic(IReadOnlyList<FuzzNode?> sources, IReadOnlyList<FuzzNodeDto?> destinations)
    {
        var forward = new Dictionary<FuzzNode, FuzzNodeDto>(ReferenceEqualityComparer.Instance);
        var backward = new Dictionary<FuzzNodeDto, FuzzNode>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(FuzzNode Source, FuzzNodeDto Destination, string Path)>();

        string? Pair(FuzzNode? s, FuzzNodeDto? d, string path)
        {
            if (s is null) return d is null ? null : $"{path}: source is null but destination is not";
            if (d is null) return $"{path}: source node {s.Id} mapped to null";
            if (forward.TryGetValue(s, out var known))
            {
                return ReferenceEquals(known, d) ? null : $"{path}: source node {s.Id} mapped to two different destination instances (identity lost)";
            }

            if (backward.TryGetValue(d, out var owner))
            {
                return $"{path}: one destination instance stands for source nodes {owner.Id} and {s.Id}";
            }

            forward.Add(s, d);
            backward.Add(d, s);
            pending.Push((s, d, path));
            return null;
        }

        string? PairList(List<FuzzNode>? s, List<FuzzNodeDto>? d, string path)
        {
            // AllowNullCollections is off (the default), so a null source collection maps to an empty one.
            if (d is null) return $"{path}: destination collection is null";
            var count = s?.Count ?? 0;
            if (d.Count != count) return $"{path}: {count} source items but {d.Count} destination items";
            for (var i = 0; i < count; i++)
            {
                var error = Pair(s![i], d[i], $"{path}[{i}]");
                if (error != null) return error;
            }

            return null;
        }

        if (sources.Count != destinations.Count) return $"root: {sources.Count} sources but {destinations.Count} destinations";
        for (var i = 0; i < sources.Count; i++)
        {
            var error = Pair(sources[i], destinations[i], $"root[{i}]");
            if (error != null) return error;
        }

        while (pending.Count > 0)
        {
            var (s, d, path) = pending.Pop();
            var error = Values(s, d, path)
                ?? Pair(s.Next, d.Next, $"node{s.Id}.Next")
                ?? Pair(s.Parent, d.Parent, $"node{s.Id}.Parent")
                ?? PairList(s.Children, d.Children, $"node{s.Id}.Children")
                ?? PairList(s.Peers, d.Peers, $"node{s.Id}.Peers");
            if (error != null) return error;
        }

        return null;
    }

    /// <summary>
    /// Without reference preservation and with <c>MaxDepth(maxDepth)</c>, the destination is the source unfolded into a
    /// tree, cut at <paramref name="maxDepth"/> levels (the root is level 1): a reference past the limit maps to null and
    /// a collection past the limit maps to an empty collection. Returns null when it holds, or what is wrong.
    /// <paramref name="mappedDepth"/> is the deepest level found in the destination.
    /// </summary>
    public static string? CheckUnfolded(FuzzNode source, FuzzNodeDto? destination, int maxDepth, out int mappedDepth)
    {
        mappedDepth = 0;
        if (destination is null) return "root mapped to null";

        var seen = new HashSet<FuzzNodeDto>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(FuzzNode Source, FuzzNodeDto Destination, int Depth, string Path)>();
        pending.Push((source, destination, 1, "root"));

        while (pending.Count > 0)
        {
            var (s, d, depth, path) = pending.Pop();
            mappedDepth = Math.Max(mappedDepth, depth);
            if (depth > maxDepth) return $"{path}: mapped at depth {depth}, past MaxDepth({maxDepth})";
            if (!seen.Add(d)) return $"{path}: destination instance reached twice without reference preservation";

            var error = Values(s, d, path);
            if (error != null) return error;

            string? Child(FuzzNode? sc, FuzzNodeDto? dc, string childPath)
            {
                if (sc is null) return dc is null ? null : $"{childPath}: source is null but destination is not";
                if (depth + 1 > maxDepth) return dc is null ? null : $"{childPath}: mapped at depth {depth + 1}, past MaxDepth({maxDepth})";
                if (dc is null) return $"{childPath}: source node {sc.Id} at depth {depth + 1} mapped to null (within MaxDepth({maxDepth}))";
                pending.Push((sc, dc, depth + 1, childPath));
                return null;
            }

            string? Children(List<FuzzNode>? sl, List<FuzzNodeDto>? dl, string listPath)
            {
                if (dl is null) return $"{listPath}: destination collection is null";
                var count = sl?.Count ?? 0;
                if (depth + 1 > maxDepth)
                {
                    // Observed engine behaviour: each element past the limit maps to null, the collection keeps its length.
                    if (dl.Count != count) return $"{listPath}: {count} source items but {dl.Count} destination items past MaxDepth";
                    for (var i = 0; i < dl.Count; i++)
                    {
                        if (dl[i] is not null) return $"{listPath}[{i}]: mapped at depth {depth + 1}, past MaxDepth({maxDepth})";
                    }

                    return null;
                }

                if (dl.Count != count) return $"{listPath}: {count} source items but {dl.Count} destination items";
                for (var i = 0; i < count; i++)
                {
                    var e = Child(sl![i], dl[i], $"{listPath}[{i}]");
                    if (e != null) return e;
                }

                return null;
            }

            error = Child(s.Next, d.Next, path + ".Next")
                ?? Child(s.Parent, d.Parent, path + ".Parent")
                ?? Children(s.Children, d.Children, path + ".Children")
                ?? Children(s.Peers, d.Peers, path + ".Peers");
            if (error != null) return error;
        }

        return null;
    }

    /// <summary>The number of nodes in the destination tree that <see cref="CheckUnfolded"/> would walk, or -1 past <paramref name="limit"/>.</summary>
    public static long UnfoldedSize(FuzzNode source, int maxDepth, long limit)
    {
        long count = 0;
        var pending = new Stack<(FuzzNode Node, int Depth)>();
        pending.Push((source, 1));
        while (pending.Count > 0)
        {
            var (n, depth) = pending.Pop();
            if (++count > limit) return -1;
            if (depth == maxDepth) continue;
            if (n.Next != null) pending.Push((n.Next, depth + 1));
            if (n.Parent != null) pending.Push((n.Parent, depth + 1));
            foreach (var c in n.Children ?? new List<FuzzNode>()) pending.Push((c, depth + 1));
            foreach (var c in n.Peers ?? new List<FuzzNode>()) pending.Push((c, depth + 1));
        }

        return count;
    }

    /// <summary>Walks a <see cref="FuzzNodeDto.Next"/> chain iteratively and returns its length; checks ids count up from 0.</summary>
    public static int ChainLength(FuzzNodeDto? head, out string? error)
    {
        error = null;
        var length = 0;
        var seen = new HashSet<FuzzNodeDto>(ReferenceEqualityComparer.Instance);
        for (var n = head; n != null; n = n.Next)
        {
            if (!seen.Add(n)) { error = $"cycle at chain position {length}"; return length; }
            if (n.Id != length) { error = $"chain position {length} has id {n.Id}"; return length; }
            length++;
        }

        return length;
    }

    private static string? Values(FuzzNode s, FuzzNodeDto d, string path)
    {
        if (s.Id != d.Id) return $"{path}: Id {s.Id} mapped to {d.Id}";
        if (!string.Equals(s.Name, d.Name, StringComparison.Ordinal)) return $"{path}: Name '{s.Name}' mapped to '{d.Name}'";
        return null;
    }
}
