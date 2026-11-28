using System.Collections.Frozen;
using System.Text.Json;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Compilation;

/// <summary>
/// A node prepared for Runtime: the command definition is already looked up, the parameters carry
/// their defaults, and a module call points at the compiled graph it runs. Immutable once the
/// <see cref="CompiledProject"/> that holds it is built.
/// </summary>
public sealed class CompiledNode
{
    internal CompiledNode(GraphNode node, ICommandDefinition definition, FrozenDictionary<string, JsonElement> parameters)
    {
        Node = node;
        Definition = definition;
        Parameters = parameters;
    }

    public GraphNode Node { get; }

    public string Id => Node.Id;

    /// <summary>The definition registered for <see cref="GraphNode.Type"/>.</summary>
    public ICommandDefinition Definition { get; }

    /// <summary>
    /// Parameter values of the node; a parameter the node does not set (or sets to null) has the
    /// <c>Default</c> of its <c>ParameterDefinition</c> when it declares one.
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement> Parameters { get; }

    /// <summary>The module a <c>flow.callModule</c> node runs; null for every other node.</summary>
    public CompiledGraph? CalledModule { get; internal set; }
}
