using AutoGameKit.Agent;
using AutoGameKit.Agent.Actions;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Vision.Embedding.Interfaces;

namespace AutoGameKit.Runtime.Agent;

/// <summary>Plugs the Agent into the services handed to <see cref="RunCoordinator"/>.</summary>
public static class AgentRuntimeServicesExtensions
{
    /// <summary>Copy of <paramref name="services"/> whose stuck handler is <paramref name="handler"/>.</summary>
    public static RuntimeServices WithAgentStuckHandler(this RuntimeServices services, AgentStuckHandler handler)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(handler);
        return services with { StuckHandler = handler };
    }

    /// <summary>
    /// Copy of <paramref name="services"/> with an <see cref="AgentStuckHandler"/> built from the Agent parts,
    /// using the logger factory and time provider of <paramref name="services"/>.
    /// </summary>
    /// <param name="advisor">Null = situation store only.</param>
    public static RuntimeServices WithAgentStuckHandler(this RuntimeServices services, IImageEmbedder embedder, ISituationStore store,
        IVisionAdvisor? advisor, StuckResolverOptions? options = null, AgentActionSanitizer? sanitizer = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.WithAgentStuckHandler(new AgentStuckHandler(embedder, store, advisor, options, sanitizer, services.LoggerFactory, services.TimeProvider));
    }
}
