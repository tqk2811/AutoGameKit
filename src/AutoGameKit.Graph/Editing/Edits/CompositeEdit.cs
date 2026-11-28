using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Several edits applied, validated and undone as one step (an MCP batch, a paste, removing an
/// output together with its edges). Each part sees the state left by the previous one; if one part
/// throws, nothing is committed.
/// </summary>
public sealed class CompositeEdit : GraphEdit
{
    private readonly string _description;
    private readonly IReadOnlyList<IGraphEdit> _edits;

    public CompositeEdit(string description, IEnumerable<IGraphEdit> edits)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(edits);
        _description = description;
        _edits = edits.ToList();
        if (_edits.Count == 0)
            throw new ArgumentException("A composite edit needs at least one edit.", nameof(edits));
    }

    public override string Description => _description;

    public IReadOnlyList<IGraphEdit> Edits => _edits;

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
    {
        foreach (IGraphEdit edit in _edits)
            project = edit.Apply(project, context);
        return project;
    }
}
