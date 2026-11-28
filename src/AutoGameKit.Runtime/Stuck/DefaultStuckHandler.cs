using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoGameKit.Runtime.Stuck;

/// <summary>
/// Reports the stuck and resolves nothing: the session then follows a connected <c>stuck</c> branch of a
/// calling module node, or ends as stuck. Replaced by the Agent project (situation store + AI).
/// </summary>
public sealed class DefaultStuckHandler : IStuckHandler
{
    private readonly ILogger _logger;

    public DefaultStuckHandler(ILogger<DefaultStuckHandler>? logger = null)
    {
        _logger = logger ?? NullLogger<DefaultStuckHandler>.Instance;
    }

    public Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        _logger.LogWarning("{Device} stuck at {Module}/{Node} ({Reason}): {Message}",
            context.DeviceKey, context.Module ?? "<project>", context.NodeId, context.Reason, context.Message);
        return Task.FromResult(StuckResolution.Unresolved("No stuck handler configured."));
    }
}
