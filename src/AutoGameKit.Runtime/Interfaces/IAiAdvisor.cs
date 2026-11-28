using AutoGameKit.Runtime.Models;

namespace AutoGameKit.Runtime.Interfaces;

/// <summary>
/// Answers the "ask AI" command: a screen plus a question, back one of the allowed choices.
/// The real implementation comes from the Agent project; <see cref="Stuck.NullAiAdvisor"/> answers nothing.
/// <para>Called from many sessions at once: must be thread-safe. The hourly quota is checked by the caller.</para>
/// </summary>
public interface IAiAdvisor
{
    Task<AiAdvice> AskAsync(AiQuestion question, CancellationToken cancellationToken);
}
