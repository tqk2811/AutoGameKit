using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Runtime.Interfaces;

namespace AutoGameKit.Runtime.Commands;

/// <summary>
/// A command declared and executed by one class: <see cref="Graph.Commands.CommandRegistry.RegisterAssembly"/>
/// picks it up as a definition, <see cref="Executors.ExecutorRegistry.RegisterAssembly"/> as an executor.
/// Plugins may derive from it too. Must stay stateless (one instance serves every session).
/// </summary>
public abstract class RuntimeCommand : CommandDefinition, ICommandExecutor
{
    public abstract Task<string> ExecuteAsync(CommandContext context);

    protected static BranchDefinition Branch(string id, string displayName, bool unconnectedMeansStuck = false)
        => new() { Id = id, DisplayName = displayName, UnconnectedMeansStuck = unconnectedMeansStuck };

    protected static ParameterDefinition Parameter(string name, string displayName, ParameterKind kind, bool required = false,
        object? fallback = null, string? description = null, IReadOnlyList<string>? values = null)
        => new()
        {
            Name = name,
            DisplayName = displayName,
            Kind = kind,
            Required = required,
            Default = fallback is null ? null : Graph.Helpers.JsonValues.From(fallback),
            Description = description,
            EnumValues = values,
        };

    protected static readonly BranchDefinition NextBranch = Branch(BranchIds.Next, "Tiếp");
}
