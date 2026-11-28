namespace AutoGameKit.Editor.ViewModels;

/// <summary>An edge: the <see cref="Source"/> output branch goes to the <see cref="Target"/> input.</summary>
public sealed class ConnectionViewModel(ConnectorViewModel source, ConnectorViewModel target)
{
    public ConnectorViewModel Source { get; } = source;

    public ConnectorViewModel Target { get; } = target;

    public string Branch => Source.Branch!;

    public string Label => Source.Title;

    public override string ToString() => $"{Source} -> {Target.Node.Id}";
}
