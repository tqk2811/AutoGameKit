using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;

namespace AutoGameKit.Runtime.Agent;

/// <summary>
/// Wraps the advisor of ONE stuck call: as soon as it answers with <see cref="VisionAdvice.ReachedModel"/>, marks the
/// call's quota as spent, so a later failure of that stuck call (cancel while saving the pattern...) never refunds it.
/// </summary>
internal sealed class QuotaTrackingAdvisor(IVisionAdvisor inner, RuntimeBudgetQuota quota) : IVisionAdvisor
{
    public string Name => inner.Name;

    public async Task<VisionAdvice> AdviseAsync(VisionAdviceRequest request, CancellationToken cancellationToken = default)
    {
        VisionAdvice advice = await inner.AdviseAsync(request, cancellationToken).ConfigureAwait(false);
        if (advice.ReachedModel)
            quota.MarkReachedModel();
        return advice;
    }
}
