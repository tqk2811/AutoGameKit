using AutoGameKit.Runtime.Agent;

namespace AutoGameKit.Editor.Agents;

/// <summary>
/// The stuck handler of one run and what it needs (embedder, store host, advisor, HTTP client).
/// Owns every resource in <see cref="_owned"/>: dispose it after the run.
/// </summary>
public sealed class AgentResources : IAsyncDisposable
{
    private readonly List<object> _owned;

    internal AgentResources(AgentStuckHandler handler, string description, List<object> owned)
    {
        Handler = handler;
        Description = description;
        _owned = owned;
    }

    public AgentStuckHandler Handler { get; }

    /// <summary>What was set up, for the run log (no secrets).</summary>
    public string Description { get; }

    public async ValueTask DisposeAsync()
    {
        // Reverse order: the handler's parts go before the client they use.
        for (int i = _owned.Count - 1; i >= 0; i--)
        {
            switch (_owned[i])
            {
                case IAsyncDisposable asyncDisposable:
                    await asyncDisposable.DisposeAsync();
                    break;
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
            }
        }
        _owned.Clear();
    }
}
