using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Runtime.Commands;
using Microsoft.Extensions.Time.Testing;

namespace AutoGameKit.Runtime.Tests.Fakes;

// Plugin-style command of the test assembly, registered with CommandCatalog.RegisterAssembly.

/// <summary>
/// Busy work that takes <c>ms</c> of time WITHOUT waiting on purpose: advances the session's fake clock
/// (<see cref="FakeTimeProvider"/> or <see cref="SignalingTimeProvider"/>). Branch <c>next</c>.
/// </summary>
public sealed class TestAdvanceTimeCommand : RuntimeCommand
{
    public override string TypeId => "test.advanceTime";

    public override string DisplayName => "Test advance time";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => [Parameter("ms", "Milliseconds", ParameterKind.Integer, fallback: 0)];

    protected override IReadOnlyList<BranchDefinition> Branches => [NextBranch];

    public override Task<string> ExecuteAsync(CommandContext context)
    {
        TimeSpan by = TimeSpan.FromMilliseconds(context.GetInteger("ms", 0));
        switch (context.Time)
        {
            case SignalingTimeProvider signaling:
                signaling.Fake.Advance(by);
                break;
            case FakeTimeProvider fake:
                fake.Advance(by);
                break;
            default:
                throw new InvalidOperationException("test.advanceTime needs a fake time provider.");
        }
        return Task.FromResult(BranchIds.Next);
    }
}
