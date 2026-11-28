using System.Collections.Frozen;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Compilation;

/// <summary>
/// A <see cref="ProjectSnapshot"/> prepared for Runtime: every graph compiled to frozen lookups,
/// tagged with the revision it came from so a run can tell when the document moved on.
/// Immutable and thread-safe.
/// </summary>
public sealed class CompiledProject
{
    private CompiledProject(ProjectSnapshot snapshot, CompiledGraph graph, FrozenDictionary<string, CompiledGraph> modules)
    {
        Snapshot = snapshot;
        Graph = graph;
        Modules = modules;
    }

    public ProjectSnapshot Snapshot { get; }

    public long Revision => Snapshot.Revision;

    public ProjectModel Project => Snapshot.Project;

    /// <summary>The project graph (module calls).</summary>
    public CompiledGraph Graph { get; }

    /// <summary>Compiled modules by name, case-insensitive like <see cref="ProjectModel.Modules"/>.</summary>
    public FrozenDictionary<string, CompiledGraph> Modules { get; }

    /// <summary>Compiles a snapshot that has no blocking issue.</summary>
    /// <exception cref="InvalidOperationException">The snapshot report has blocking issues: Runtime must not run it.</exception>
    public static CompiledProject Compile(ProjectSnapshot snapshot, CommandRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(registry);
        if (snapshot.Report.HasBlocking)
        {
            throw new InvalidOperationException(
                $"Revision {snapshot.Revision} has blocking issues and cannot run: {snapshot.Report.Issues.First(x => x.IsBlocking)}");
        }

        CompiledGraph graph = CompiledGraph.Compile(null, snapshot.Project.Graph, registry);
        FrozenDictionary<string, CompiledGraph> modules = snapshot.Project.Modules.Values.ToFrozenDictionary(
            x => x.Name, x => CompiledGraph.Compile(x.Name, x.Graph, registry), StringComparer.OrdinalIgnoreCase);
        return new CompiledProject(snapshot, graph, modules);
    }
}
