namespace AutoGameKit.Runtime.Models;

/// <summary>Output of <see cref="Interfaces.IAiAdvisor.AskAsync"/>.</summary>
public sealed record AiAdvice
{
    /// <summary>One of <see cref="AiQuestion.Choices"/>; null or anything else takes the <c>failure</c> branch.</summary>
    public string? Choice { get; init; }

    /// <summary>Free text answer, stored in the node's variable when it names one.</summary>
    public string? Answer { get; init; }

    public static AiAdvice None { get; } = new();
}
