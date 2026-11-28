using System.Collections.Concurrent;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Runtime.Commands;

namespace AutoGameKit.Runtime.Tests.Fakes;

/// <summary>
/// Waits until <c>count</c> sessions of the same project (keyed by project name) are inside it at once:
/// proves sessions run in parallel. Branches <c>next</c>, <c>failure</c> (not all arrived within 10 s).
/// </summary>
public sealed class TestRendezvousCommand : RuntimeCommand
{
    private static readonly ConcurrentDictionary<string, CountdownEvent> _gates = new();

    public override string TypeId => "test.rendezvous";

    public override string DisplayName => "Test rendezvous";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => [Parameter("count", "Count", ParameterKind.Integer, fallback: 2)];

    protected override IReadOnlyList<BranchDefinition> Branches => [NextBranch, Branch(BranchIds.Failure, "failure")];

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        CountdownEvent gate = _gates.GetOrAdd(context.Session.Project.Project.Name, _ => new CountdownEvent((int)context.GetInteger("count", 2)));
        gate.Signal();
        bool all = await Task.Run(() => gate.Wait(TimeSpan.FromSeconds(10), context.CancellationToken), context.CancellationToken);
        return all ? BranchIds.Next : BranchIds.Failure;
    }
}
