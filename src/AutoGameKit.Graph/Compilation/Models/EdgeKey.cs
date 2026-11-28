namespace AutoGameKit.Graph.Compilation.Models;

/// <summary>(source node, branch): identifies an edge. Strings compare ordinally.</summary>
internal readonly record struct EdgeKey(string From, string Branch);
