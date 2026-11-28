using AutoGameKit.Device.Enums;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Actions;

/// <summary>Presses a key (<see cref="DeviceKey"/> name).</summary>
public sealed class KeyCommand : ActionCommand
{
    public const string Id = "action.key";
    public const string KeyParameter = "key";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
        [Parameter(KeyParameter, "Phím", ParameterKind.Enum, required: true, values: Enum.GetNames<DeviceKey>())];

    public override string TypeId => Id;

    public override string DisplayName => "Gõ phím";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override async Task<string> ActAsync(CommandContext context)
    {
        string name = context.GetRequiredString(KeyParameter);
        if (!Enum.TryParse(name, ignoreCase: false, out DeviceKey key) || !Enum.IsDefined(key))
            throw new InvalidOperationException($"Unknown key '{name}'.");
        await context.Device.KeyAsync(key, context.CancellationToken);
        return BranchIds.Next;
    }
}
