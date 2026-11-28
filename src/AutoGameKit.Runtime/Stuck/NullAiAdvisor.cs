using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;

namespace AutoGameKit.Runtime.Stuck;

/// <summary>No AI configured: every question gets no choice, so "ask AI" takes its <c>failure</c> branch.</summary>
public sealed class NullAiAdvisor : IAiAdvisor
{
    public static NullAiAdvisor Instance { get; } = new();

    public Task<AiAdvice> AskAsync(AiQuestion question, CancellationToken cancellationToken) => Task.FromResult(AiAdvice.None);
}
