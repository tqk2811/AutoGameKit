using AutoGameKit.Graph.Commands.Interfaces;

namespace AutoGameKit.Editor.ViewModels;

/// <summary>An entry of the command palette.</summary>
public sealed class CommandItemViewModel(ICommandDefinition definition)
{
    public ICommandDefinition Definition { get; } = definition;

    public string TypeId => Definition.TypeId;

    public string DisplayName => Definition.DisplayName;

    public string Group => Definition.Group;

    public string ToolTip => $"{Definition.TypeId}{(Definition.Description is null ? "" : Environment.NewLine + Definition.Description)}";

    public override string ToString() => DisplayName;
}
