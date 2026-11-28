using AutoGameKit.Editor.Services.Interfaces;

namespace AutoGameKit.Editor.Tests.Fakes;

/// <summary>Runs posted work at once, serialized, so tests see document changes synchronously.</summary>
internal sealed class InlineDispatcher : IUiDispatcher
{
    private readonly Lock _sync = new();

    public bool CheckAccess() => true;

    public void Post(Action action)
    {
        lock (_sync)
            action();
    }
}
