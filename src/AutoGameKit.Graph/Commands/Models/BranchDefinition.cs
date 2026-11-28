namespace AutoGameKit.Graph.Commands.Models;

/// <summary>Declares one outgoing branch of a command.</summary>
public sealed record BranchDefinition
{
    /// <summary>Id saved in <c>GraphEdge.Branch</c> (see <c>BranchIds</c>).</summary>
    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    /// <summary>
    /// True when leaving the branch unconnected is a valid design: Runtime treats it as stuck and
    /// starts stuck handling (for example <c>timeout</c>). Other unconnected branches are warnings.
    /// </summary>
    public bool UnconnectedMeansStuck { get; init; }
}
