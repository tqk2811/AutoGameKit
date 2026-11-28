using System.Text.Json.Serialization;
using AutoGameKit.Graph.Commands;

namespace AutoGameKit.Graph.Models;

/// <summary>A module: the command graph saved in <c>modules/&lt;name&gt;.json</c>.</summary>
public sealed class ModuleModel
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Also the file name, so it must be a valid file name (see <c>ModuleNames</c>).</summary>
    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>
    /// Results the module can return (<c>flow.return</c> nodes pick one). They become the outgoing
    /// branches of every node calling this module. <see cref="BranchIds.Stuck"/> is implicit and
    /// must not be listed.
    /// </summary>
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<string> Outputs { get; } = [];

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<VariableDefinition> Variables { get; } = [];

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public GraphModel Graph { get; } = new();

    /// <summary>Creates an empty module returning <c>success</c> or <c>failure</c>.</summary>
    public static ModuleModel Create(string name)
    {
        ModuleModel module = new() { Name = name };
        module.Outputs.AddRange([BranchIds.Success, BranchIds.Failure]);
        return module;
    }

    public ModuleModel Clone()
    {
        ModuleModel clone = new() { SchemaVersion = SchemaVersion, Name = Name, Description = Description };
        clone.Outputs.AddRange(Outputs);
        clone.Variables.AddRange(Variables.Select(x => x.DeepCopy()));
        clone.Graph.Nodes.AddRange(Graph.Nodes.Select(x => x.Clone()));
        clone.Graph.Edges.AddRange(Graph.Edges);
        return clone;
    }
}
