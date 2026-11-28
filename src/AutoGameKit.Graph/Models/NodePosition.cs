namespace AutoGameKit.Graph.Models;

/// <summary>Position of a node on the Editor canvas. Runtime ignores it.</summary>
public readonly record struct NodePosition
{
    public NodePosition(double x, double y)
    {
        X = x;
        Y = y;
    }

    public double X { get; init; }

    public double Y { get; init; }
}
