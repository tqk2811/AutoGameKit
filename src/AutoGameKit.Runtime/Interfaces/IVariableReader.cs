namespace AutoGameKit.Runtime.Interfaces;

/// <summary>Variables an expression can read.</summary>
public interface IVariableReader
{
    bool TryGet(string name, out object? value);
}
