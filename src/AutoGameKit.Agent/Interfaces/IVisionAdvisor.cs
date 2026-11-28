using AutoGameKit.Agent.Models;

namespace AutoGameKit.Agent.Interfaces;

/// <summary>
/// Last tier of Plan 4: a vision model looks at the screen and proposes actions. Implementations never throw
/// for remote failures (they return <see cref="Enums.VisionAdviceStatus.Failed"/>); cancellation still throws.
/// </summary>
public interface IVisionAdvisor
{
    /// <summary>Short id for logs and the situation source, e.g. <c>claude-cli</c>.</summary>
    string Name { get; }

    Task<VisionAdvice> AdviseAsync(VisionAdviceRequest request, CancellationToken cancellationToken = default);
}
