namespace AutoGameKit.Editor.Services;

/// <summary>Releases one <see cref="EditorSession.BlockAgentEdits"/> once (later calls do nothing).</summary>
internal sealed class AgentEditBlock(EditorSession session) : IDisposable
{
    private int _released;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
            session.ReleaseAgentEdits();
    }
}
