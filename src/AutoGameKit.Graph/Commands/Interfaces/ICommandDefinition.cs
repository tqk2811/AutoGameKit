using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Commands.Interfaces;

/// <summary>
/// Declaration of a command type: what the Editor, MCP and the validator need to know. It holds no
/// execution logic: Runtime keeps its own executors keyed by <see cref="TypeId"/> and must have one
/// for every registered definition before running a graph. A plugin usually ships both, the
/// definition (found by <c>CommandRegistry.RegisterAssembly</c>) and the executor for Runtime.
/// <para>Implementations must be immutable and thread-safe: the registry shares one instance.</para>
/// </summary>
public interface ICommandDefinition
{
    /// <summary>
    /// Stable id saved in files, <c>&lt;group or vendor&gt;.&lt;name&gt;</c> in camelCase, for example
    /// <c>vision.findImage</c>. Never rename it: saved projects would stop loading the node.
    /// </summary>
    string TypeId { get; }

    string DisplayName { get; }

    /// <summary>Palette group, see <c>CommandGroups</c> (plugins may add groups).</summary>
    string Group { get; }

    string? Description { get; }

    GraphLevel Levels { get; }

    CommandRole Role { get; }

    IReadOnlyList<ParameterDefinition> Parameters { get; }

    /// <summary>
    /// Outgoing branches of <paramref name="node"/>. Most commands return a fixed list; some depend on
    /// the node (a module call has the outputs of the called module). Returns null when they cannot
    /// be known yet (for example the called module does not exist); the validator then skips branch
    /// checks for the node and the command reports the cause through <see cref="Validate"/>.
    /// </summary>
    IReadOnlyList<BranchDefinition>? GetBranches(GraphNode node, ProjectModel project);

    /// <summary>
    /// Command-specific checks, run after the generic ones (parameter kinds, branches, required values).
    /// The result may only depend on the node, its module, the project variables, the project
    /// settings and the names and outputs of the modules: the validator reuses it while those do not
    /// change. A definition that throws gets a blocking <c>CommandValidationFailed</c> issue.
    /// </summary>
    IEnumerable<GraphIssue> Validate(NodeValidationContext context) => [];
}
