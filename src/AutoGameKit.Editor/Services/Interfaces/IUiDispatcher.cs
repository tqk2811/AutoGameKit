namespace AutoGameKit.Editor.Services.Interfaces;

/// <summary>Runs work on the UI thread; tests use an inline implementation.</summary>
public interface IUiDispatcher
{
    /// <summary>True when the caller is on the UI thread.</summary>
    bool CheckAccess();

    /// <summary>Queues <paramref name="action"/> on the UI thread (or runs it now when already there and inline is allowed).</summary>
    void Post(Action action);
}
