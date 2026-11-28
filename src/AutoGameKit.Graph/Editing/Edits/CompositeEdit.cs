using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Several edits applied, validated and undone as one step (an MCP batch, a paste, removing an
/// output together with its edges). If one part fails, the parts already applied are reverted.
/// </summary>
public sealed class CompositeEdit : GraphEdit
{
    private readonly string _description;
    private readonly IReadOnlyList<IGraphEdit> _edits;

    public CompositeEdit(string description, IEnumerable<IGraphEdit> edits)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        _description = description;
        _edits = edits.ToList();
        if (_edits.Count == 0)
            throw new ArgumentException("A composite edit needs at least one edit.", nameof(edits));
    }

    public override string Description => _description;

    public IReadOnlyList<IGraphEdit> Edits => _edits;

    public override void Apply(GraphEditContext context)
    {
        int applied = 0;
        try
        {
            for (; applied < _edits.Count; applied++)
                _edits[applied].Apply(context);
        }
        catch
        {
            for (int i = applied - 1; i >= 0; i--)
                _edits[i].Revert(context);
            throw;
        }
    }

    public override void Revert(GraphEditContext context)
    {
        for (int i = _edits.Count - 1; i >= 0; i--)
            _edits[i].Revert(context);
    }
}
