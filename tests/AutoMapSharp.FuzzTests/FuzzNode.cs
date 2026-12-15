using System.Collections.Generic;

namespace AutoMapSharp.FuzzTests;

/// <summary>The source node of a fuzzed graph. Every reference member can form cycles or shared references.</summary>
public class FuzzNode
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public FuzzNode? Next { get; set; }
    public FuzzNode? Parent { get; set; }
    public List<FuzzNode>? Children { get; set; }
    public List<FuzzNode>? Peers { get; set; }
}

/// <summary>The destination mirror of <see cref="FuzzNode"/>, member for member.</summary>
public class FuzzNodeDto
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public FuzzNodeDto? Next { get; set; }
    public FuzzNodeDto? Parent { get; set; }
    public List<FuzzNodeDto>? Children { get; set; }
    public List<FuzzNodeDto>? Peers { get; set; }
}
