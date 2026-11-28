using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Models;

namespace AutoGameKit.Agent.Tests;

internal static class TestData
{
    /// <summary>Unit vector along one axis, optionally tilted toward the next axis (cosine with the pure axis = cos(tilt)).</summary>
    public static float[] Vector(int dimension, int axis, double tilt = 0)
    {
        var vector = new float[dimension];
        vector[axis] = (float)Math.Cos(tilt);
        vector[(axis + 1) % dimension] = (float)Math.Sin(tilt);
        return vector;
    }

    public static SituationRecord Record(
        float[] embedding,
        string projectId = "p1",
        string? moduleId = "login",
        SituationStatus status = SituationStatus.Pending,
        int success = 0,
        int failure = 0)
        => new()
        {
            Id = Guid.NewGuid(),
            Embedding = embedding,
            Context = new SituationContext { ProjectId = projectId, ModuleId = moduleId, NodeId = "n1", GameId = "g", ScreenWidth = 1280, ScreenHeight = 720 },
            Actions =
            [
                new AgentAction { Kind = AgentActionKind.Tap, X = 0.5, Y = 0.25 },
                new AgentAction { Kind = AgentActionKind.Wait, DurationMs = 500 },
                new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" },
            ],
            Explanation = "close popup",
            Source = SituationSource.Ai,
            Status = status,
            SuccessCount = success,
            FailureCount = failure,
            ImageReference = "situations/x.png",
        };
}
