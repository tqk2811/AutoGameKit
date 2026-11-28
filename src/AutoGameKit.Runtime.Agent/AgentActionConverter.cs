using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Runtime.Models;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Runtime.Agent;

/// <summary>
/// Turns the (already sanitized) actions of the Agent into a Runtime <see cref="StuckResolution"/>. Points stay
/// normalized and are clamped to 0..1; an action that cannot be expressed is dropped and logged. The first
/// <see cref="AgentActionKind.JumpToNode"/> to a node of <c>availableNodes</c> ends the list (the session leaves the
/// node there): the device actions before it run first, anything after it is dropped.
/// </summary>
public static class AgentActionConverter
{
    /// <summary>Swipe duration used when the Agent action gives none.</summary>
    public static readonly TimeSpan DefaultSwipeDuration = TimeSpan.FromMilliseconds(300);

    /// <summary>Null when no usable action is left.</summary>
    public static StuckResolution? ToResolution(IEnumerable<AgentAction> actions, IReadOnlyCollection<string>? availableNodes,
        string? note, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(logger);
        List<ReplayAction> replay = [];
        string? jump = null;
        foreach (AgentAction action in actions)
        {
            if (jump is not null)
            {
                logger.LogWarning("Dropping agent action {Kind} after the jump to '{Node}'.", action?.Kind, jump);
                continue;
            }
            if (action?.Kind == AgentActionKind.JumpToNode)
            {
                if (action.NodeId is string node && availableNodes is not null && availableNodes.Contains(node))
                    jump = node;
                else
                    logger.LogWarning("Dropping agent jump to unknown node '{Node}'.", action.NodeId);
                continue;
            }
            if (ToReplayAction(action) is ReplayAction converted)
                replay.Add(converted);
            else
                logger.LogWarning("Dropping agent action that has no replay form: {Action}", action);
        }
        if (jump is not null)
            return StuckResolution.JumpTo(null, jump, replay, note);
        return replay.Count == 0 ? null : StuckResolution.Retry(replay, note);
    }

    /// <summary>One device action; null for a jump or an action missing what it needs.</summary>
    public static ReplayAction? ToReplayAction(AgentAction? action)
    {
        if (action is null)
            return null;
        switch (action.Kind)
        {
            case AgentActionKind.Tap:
                return Point(action.X) is double x && Point(action.Y) is double y ? ReplayAction.Tap(x, y) : null;
            case AgentActionKind.Swipe:
                if (Point(action.X) is not double sx || Point(action.Y) is not double sy || Point(action.X2) is not double ex || Point(action.Y2) is not double ey)
                    return null;
                TimeSpan duration = action.DurationMs is int ms && ms > 0 ? TimeSpan.FromMilliseconds(ms) : DefaultSwipeDuration;
                return ReplayAction.Swipe(sx, sy, ex, ey, duration);
            case AgentActionKind.Key:
                return action.Key is string name && Enum.TryParse(name, true, out DeviceKey key) && Enum.IsDefined(key) && key != DeviceKey.Power
                    ? ReplayAction.Press(key)
                    : null;
            case AgentActionKind.Text:
                return action.Text is string text ? ReplayAction.Type(text) : null;
            case AgentActionKind.Wait:
                return action.DurationMs is int wait && wait >= 0 ? ReplayAction.Wait(TimeSpan.FromMilliseconds(wait)) : null;
            case AgentActionKind.Back:
                return ReplayAction.Back();
            case AgentActionKind.Home:
                return ReplayAction.Home();
            default:
                return null;
        }
    }

    private static double? Point(double? value) => value is double v && double.IsFinite(v) ? Math.Clamp(v, 0, 1) : null;
}
