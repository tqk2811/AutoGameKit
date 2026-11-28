using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Runtime.Commands.Recognition;

/// <summary>
/// Waits until the named screen shows. Branches: <c>found</c>, <c>timeout</c> (left unconnected it means stuck,
/// as in Plan 3.2).
/// </summary>
public sealed class WaitScreenCommand : RecognitionCommand
{
    public const string Id = "recognition.waitScreen";
    public const string ScreenParameter = "screen";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
        [Parameter(ScreenParameter, "Màn hình", ParameterKind.String, required: true), .. WaitParameters()];

    public override string TypeId => Id;

    public override string DisplayName => "Chờ màn hình";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => [FoundBranch, TimeoutBranch];

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        IReadOnlyList<ScreenDefinition> screen = RecognizeScreenCommand.SelectScreens(context, context.GetRequiredString(ScreenParameter));
        Vision.Interfaces.IScreenRecognizer recognizer = RecognizeScreenCommand.RequireRecognizer(context);
        bool found = await PollAsync(context, async () => recognizer.Recognize(await context.GetScreenAsync(), screen) is not null);
        return found ? BranchIds.Found : BranchIds.Timeout;
    }
}
