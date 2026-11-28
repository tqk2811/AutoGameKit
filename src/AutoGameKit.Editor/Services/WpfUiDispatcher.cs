using System.Windows.Threading;
using AutoGameKit.Editor.Services.Interfaces;

namespace AutoGameKit.Editor.Services;

public sealed class WpfUiDispatcher(Dispatcher dispatcher) : IUiDispatcher
{
    public bool CheckAccess() => dispatcher.CheckAccess();

    public void Post(Action action) => dispatcher.BeginInvoke(action);
}
