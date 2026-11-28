using System.Collections.Immutable;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Changes the description and outputs of a module. Edges of calling nodes on a removed output are
/// kept and reported as unknown branches (blocking the run): disconnect them in the same
/// <see cref="CompositeEdit"/> to keep the project runnable.
/// </summary>
public sealed class UpdateModuleEdit(string name, string? description, IReadOnlyList<string> outputs) : GraphEdit
{
    private readonly ImmutableArray<string> _outputs = [.. outputs];

    public override string Description => $"Update module '{name}'";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
        => project.WithModule(GetModule(project, name) with { Description = description, Outputs = _outputs });
}
