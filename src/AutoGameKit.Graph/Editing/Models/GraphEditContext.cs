using AutoGameKit.Graph.Commands;

namespace AutoGameKit.Graph.Editing.Models;

/// <summary>
/// What an edit can use besides the project, and where it reports side information. One context
/// per apply: <c>GraphDocument</c> creates a new one for every attempt, so edits stay stateless.
/// Not thread-safe; an apply runs on one thread.
/// </summary>
public sealed class GraphEditContext
{
    private readonly List<string> _warnings = [];
    private readonly List<NodeReference> _addedNodes = [];

    public GraphEditContext(CommandRegistry registry)
    {
        Registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public CommandRegistry Registry { get; }

    /// <summary>Things the author should check by hand (the edit was applied).</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>Nodes added by the edit, with the ids they got.</summary>
    public IReadOnlyList<NodeReference> AddedNodes => _addedNodes;

    public void AddWarning(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        _warnings.Add(message);
    }

    public void ReportAddedNode(string? module, string nodeId) => _addedNodes.Add(new NodeReference(module, nodeId));
}
