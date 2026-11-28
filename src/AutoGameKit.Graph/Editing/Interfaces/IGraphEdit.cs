using AutoGameKit.Graph.Editing.Models;

namespace AutoGameKit.Graph.Editing.Interfaces;

/// <summary>
/// One undoable change of a project. <c>GraphDocument</c> calls <see cref="Apply"/> and
/// <see cref="Revert"/> under its lock, always in Apply / Revert / Apply... order, each on the state
/// the previous call left.
/// <para>
/// <see cref="Apply"/> must check its preconditions before touching the model and throw
/// <see cref="GraphEditException"/> when they fail, so a failed edit changes nothing.
/// </para>
/// </summary>
public interface IGraphEdit
{
    /// <summary>Short English text for the history ("Add node n3 to module Login").</summary>
    string Description { get; }

    void Apply(GraphEditContext context);

    void Revert(GraphEditContext context);
}
