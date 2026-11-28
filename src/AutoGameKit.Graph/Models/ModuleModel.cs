using System.Collections.Immutable;
using System.Text.Json;
using AutoGameKit.Graph.Commands;

namespace AutoGameKit.Graph.Models;

/// <summary>A module: the command graph saved in <c>modules/&lt;name&gt;.json</c>. Immutable.</summary>
public sealed record ModuleModel
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Also the file name, so it must be a valid file name (see <c>ModuleNames</c>).</summary>
    public required string Name { get; init; }

    public string? Description { get; init; }

    /// <summary>
    /// Results the module can return (<c>flow.return</c> nodes pick one). They become the outgoing
    /// branches of every node calling this module. <see cref="BranchIds.Stuck"/> is implicit and
    /// must not be listed.
    /// </summary>
    public ImmutableArray<string> Outputs { get; init; } = [];

    public ImmutableArray<VariableDefinition> Variables { get; init; } = [];

    public GraphModel Graph { get; init; } = GraphModel.Empty;

    /// <summary>Unknown JSON properties of the file, kept so a save does not drop them.</summary>
    public ImmutableSortedDictionary<string, JsonElement> ExtensionData
    {
        get;
        init => field = ModelDefaults.Normalize(value);
    } = ModelDefaults.EmptyJsonMap;

    /// <summary>Creates an empty module returning <c>success</c> or <c>failure</c>.</summary>
    public static ModuleModel Create(string name) => new() { Name = name, Outputs = [BranchIds.Success, BranchIds.Failure] };
}
