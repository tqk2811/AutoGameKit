using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;

namespace AutoGameKit.Runtime.Agent;

/// <summary>
/// Wraps the advisor of ONE stuck call: marks the call's quota as spent right before the request goes out, so a
/// failure from then on (the advisor throws, a cancel while the model may already be billing, a cancel while saving
/// the pattern...) never refunds it. Only an answer saying <see cref="VisionAdvice.ReachedModel"/> false, explicitly,
/// gives the refund back.
/// </summary>
internal sealed class QuotaTrackingAdvisor(IVisionAdvisor inner, RuntimeBudgetQuota quota) : IVisionAdvisor
{
    public string Name => inner.Name;

    public async Task<VisionAdvice> AdviseAsync(VisionAdviceRequest request, CancellationToken cancellationToken = default)
    {
        quota.MarkReachedModel();
        VisionAdvice advice = await inner.AdviseAsync(request, cancellationToken).ConfigureAwait(false);
        if (!advice.ReachedModel)
            quota.ClearReachedModel();
        return advice;
    }
}
