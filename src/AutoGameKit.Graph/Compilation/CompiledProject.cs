using System.Collections.Frozen;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation;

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

    /// <summary>
    /// Compiles a snapshot that has no blocking issue. The report of the snapshot is trusted only
    /// when it was made with <paramref name="registry"/>; otherwise the project is validated again
    /// with it (the compiled project then carries that fresh report).
    /// </summary>
    /// <exception cref="InvalidOperationException">The project has blocking issues: Runtime must not run it.</exception>
    public static CompiledProject Compile(ProjectSnapshot snapshot, CommandRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(registry);
        if (!ReferenceEquals(snapshot.Report.Validator?.Registry, registry))
            snapshot = snapshot with { Report = new GraphValidator(registry).Validate(snapshot.Project) };
        if (snapshot.Report.HasBlocking)
        {
            throw new InvalidOperationException(
                $"Revision {snapshot.Revision} has blocking issues and cannot run: {snapshot.Report.Issues.First(x => x.IsBlocking)}");
        }

        CompiledGraph graph = CompiledGraph.Compile(null, snapshot.Project.Graph, registry);
        FrozenDictionary<string, CompiledGraph> modules = snapshot.Project.Modules.Values.ToFrozenDictionary(
            x => x.Name, x => CompiledGraph.Compile(x.Name, x.Graph, registry), StringComparer.OrdinalIgnoreCase);

        // Module calls point at compiled graphs, which may call each other, so link after all exist.
        foreach (CompiledGraph compiled in modules.Values.Prepend(graph))
        {
            foreach (CompiledNode node in compiled.Nodes.Values)
            {
                if (node.Node.Type == CallModuleCommand.Id && CallModuleCommand.GetModuleName(node.Node) is string name
                    && modules.TryGetValue(name, out CompiledGraph? called))
                {
                    node.CalledModule = called;
                }
            }
        }
        return new CompiledProject(snapshot, graph, modules);
    }
}
