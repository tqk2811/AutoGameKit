using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Runtime.Commands.Recognition;

/// <summary>
/// Tells which known screen is showing (see <see cref="CommandContext.Screens"/>) and stores its name in
/// <c>variable</c>. <c>screens</c> limits the candidates (comma-separated names). Branches: <c>found</c>, <c>notFound</c>.
/// </summary>
public sealed class RecognizeScreenCommand : RecognitionCommand
{
    public const string Id = "recognition.recognizeScreen";
    public const string ScreensParameter = "screens";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(ScreensParameter, "Chỉ xét các màn hình", ParameterKind.String, description: "Tên cách nhau bởi dấu phẩy; bỏ trống = mọi màn hình"),
        Parameter(VariableParameter, "Lưu tên màn hình vào biến", ParameterKind.Variable),
    ];

    public override string TypeId => Id;

    public override string DisplayName => "Nhận diện màn hình";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => [FoundBranch, NotFoundBranch];

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        IReadOnlyList<ScreenDefinition> candidates = SelectScreens(context, context.GetString(ScreensParameter));
        ScreenMatch? match = RequireRecognizer(context).Recognize(await context.GetScreenAsync(), candidates);
        context.SetOutput(VariableParameter, match?.Screen.Name);
        return match is null ? BranchIds.NotFound : BranchIds.Found;
    }

    internal static Vision.Interfaces.IScreenRecognizer RequireRecognizer(CommandContext context)
        => context.Vision.ScreenRecognizer ?? throw new InvalidOperationException("No screen recognizer configured (VisionServices.ScreenRecognizer).");

    internal static IReadOnlyList<ScreenDefinition> SelectScreens(CommandContext context, string? names)
    {
        if (string.IsNullOrWhiteSpace(names))
            return context.Screens.Values.ToList();
        List<ScreenDefinition> result = [];
        foreach (string name in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result.Add(context.Screens.TryGetValue(name, out ScreenDefinition? screen)
                ? screen
                : throw new InvalidOperationException($"Screen '{name}' is not defined (project setting 'screens')."));
        }
        return result;
    }
}
