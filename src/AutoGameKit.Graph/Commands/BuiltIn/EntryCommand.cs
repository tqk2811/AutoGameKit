using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Graph.Commands.BuiltIn;

/// <summary>Start of a graph ("Bắt đầu" in the project graph, "Vào module" inside a module).</summary>
public sealed class EntryCommand : CommandDefinition
{
    public const string Id = "flow.entry";

    private static readonly IReadOnlyList<BranchDefinition> _branches =
        [new BranchDefinition { Id = BranchIds.Next, DisplayName = "Tiếp" }];

    public override string TypeId => Id;

    public override string DisplayName => "Bắt đầu";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    public override CommandRole Role => CommandRole.Entry;

    protected override IReadOnlyList<BranchDefinition> Branches => _branches;
}
