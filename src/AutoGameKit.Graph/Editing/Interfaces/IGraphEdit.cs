using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Interfaces;

/// <summary>
/// One change of a project, as a pure function from the current immutable state to the next.
/// <para>
/// An edit keeps no state between calls, so one instance can be applied any number of times, from
/// any thread. <c>GraphDocument</c> may apply it more than once when another change wins the race,
/// and undo/redo restore the stored states instead of applying it again.
/// </para>
/// <para>
/// Throw <see cref="GraphEditException"/> for a change that cannot be represented (target missing,
/// id or name taken, invalid module name). Anything the model can hold, even when the validator
/// will report it, must be applied: the report tells what to fix, and Runtime refuses to run a
/// project with blocking issues.
/// </para>
/// </summary>
public interface IGraphEdit
{
    /// <summary>Short English text for the history ("Add node n3 to module Login").</summary>
    string Description { get; }

    /// <summary>Returns the state after the edit. <paramref name="project"/> is never changed.</summary>
    ProjectModel Apply(ProjectModel project, GraphEditContext context);
}
