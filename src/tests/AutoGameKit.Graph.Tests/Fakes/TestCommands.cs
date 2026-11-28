using System.Text.Json;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Tests.Fakes;

// Public so CommandRegistry.RegisterAssembly finds them: the test assembly plays a third-party plugin.

public sealed class FindImageTestCommand : CommandDefinition
{
    public override string TypeId => "test.findImage";

    public override string DisplayName => "Tìm ảnh";

    public override string Group => CommandGroups.Recognition;

    public override IReadOnlyList<ParameterDefinition> Parameters { get; } =
    [
        new() { Name = "template", DisplayName = "Ảnh mẫu", Kind = ParameterKind.Template, Required = true },
        new() { Name = "region", DisplayName = "Vùng", Kind = ParameterKind.Region },
        new() { Name = "threshold", DisplayName = "Ngưỡng", Kind = ParameterKind.Number, Default = JsonValues.From(0.9) },
        new() { Name = "mode", DisplayName = "Chế độ", Kind = ParameterKind.Enum, EnumValues = ["fast", "exact"] },
        new() { Name = "timeoutMs", DisplayName = "Hết giờ", Kind = ParameterKind.Duration, Default = JsonValues.From(5000) },
        new() { Name = "retries", DisplayName = "Thử lại", Kind = ParameterKind.Integer },
        new() { Name = "grayscale", DisplayName = "Ảnh xám", Kind = ParameterKind.Boolean },
    ];

    protected override IReadOnlyList<BranchDefinition> Branches { get; } =
    [
        new() { Id = BranchIds.Found, DisplayName = "Tìm thấy" },
        new() { Id = BranchIds.NotFound, DisplayName = "Không thấy" },
        new() { Id = BranchIds.Timeout, DisplayName = "Hết giờ", UnconnectedMeansStuck = true },
    ];
}

public sealed class TapTestCommand : CommandDefinition
{
    public override string TypeId => "test.tap";

    public override string DisplayName => "Chạm";

    public override string Group => CommandGroups.Action;

    public override IReadOnlyList<ParameterDefinition> Parameters { get; } =
    [
        new() { Name = "point", DisplayName = "Điểm", Kind = ParameterKind.Point },
    ];

    protected override IReadOnlyList<BranchDefinition> Branches { get; } =
        [new() { Id = BranchIds.Next, DisplayName = "Tiếp" }];
}

public sealed class SetVariableTestCommand : CommandDefinition
{
    public override string TypeId => "test.setVariable";

    public override string DisplayName => "Gán biến";

    public override string Group => CommandGroups.Data;

    public override IReadOnlyList<ParameterDefinition> Parameters { get; } =
    [
        new() { Name = "variable", DisplayName = "Biến", Kind = ParameterKind.Variable, Required = true },
        new() { Name = "value", DisplayName = "Giá trị", Kind = ParameterKind.Expression },
    ];

    protected override IReadOnlyList<BranchDefinition> Branches { get; } =
        [new() { Id = BranchIds.Next, DisplayName = "Tiếp" }];
}

/// <summary>A plugin with a bug: throws from <c>GetBranches</c> or <c>Validate</c>. Constructor argument, so scanning skips it.</summary>
public sealed class ThrowingTestCommand(string typeId, bool inBranches) : CommandDefinition
{
    public override string TypeId => typeId;

    public override string DisplayName => typeId;

    public override string Group => "vendor";

    public override IReadOnlyList<BranchDefinition>? GetBranches(GraphNode node, ProjectModel project)
        => inBranches ? throw new InvalidOperationException("branches bug") : [];

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context)
        => inBranches ? [] : throw new InvalidOperationException("validate bug");
}

/// <summary>Reports an issue while the project setting "strict" is true: its result depends on Settings.</summary>
public sealed class SettingsReadingTestCommand(string typeId) : CommandDefinition
{
    public override string TypeId => typeId;

    public override string DisplayName => typeId;

    public override string Group => "vendor";

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context)
    {
        if (context.Project.Settings.TryGetValue("strict", out JsonElement value) && value.ValueKind == JsonValueKind.True)
            yield return context.CreateIssue(IssueCode.Custom, "strict mode");
    }
}

/// <summary>Needs a constructor argument, so assembly scanning skips it.</summary>
public sealed class ConfiguredTestCommand(string typeId) : CommandDefinition
{
    public override string TypeId => typeId;

    public override string DisplayName => typeId;

    public override string Group => "vendor";
}

/// <summary>Builds registries for tests.</summary>
internal static class TestRegistry
{
    public static CommandRegistry Create()
    {
        CommandRegistry registry = CommandRegistry.CreateDefault();
        registry.RegisterAssembly(typeof(TestRegistry).Assembly);
        return registry;
    }
}
