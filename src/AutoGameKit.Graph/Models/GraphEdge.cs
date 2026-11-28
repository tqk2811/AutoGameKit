namespace AutoGameKit.Graph.Models;

/// <summary>
/// Connects one outgoing branch of a node to another node. A branch has at most one edge, so
/// (<see cref="From"/>, <see cref="Branch"/>) identifies the edge.
/// </summary>
public sealed record GraphEdge
{
    public required string From { get; init; }

    /// <summary>Branch id declared by the source node's command (see <c>BranchIds</c>).</summary>
    public required string Branch { get; init; }

    public required string To { get; init; }
}
