using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Helpers;
using AutoGameKit.Runtime.Interfaces;

namespace AutoGameKit.Runtime;

/// <summary>
/// Variables of a session: one global scope (project variables) and one scope per running module call
/// (module variables) whose parent is the global scope. Names are case-sensitive.
/// <para>
/// Reads look in this scope then the parent; <see cref="Set"/> writes where the name already exists,
/// else in this scope. Thread-safe so the Editor can read a snapshot while the session runs.
/// </para>
/// </summary>
public sealed class VariableScope : IVariableReader
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);
    private readonly Lock _sync = new();

    public VariableScope(VariableScope? parent = null, IEnumerable<VariableDefinition>? definitions = null)
    {
        Parent = parent;
        foreach (VariableDefinition definition in definitions ?? [])
            _values[definition.Name] = definition.Default is { } value ? RuntimeValues.FromJson(value) : null;
    }

    public VariableScope? Parent { get; }

    public bool TryGet(string name, out object? value)
    {
        lock (_sync)
        {
            if (_values.TryGetValue(name, out value))
                return true;
        }
        if (Parent is not null)
            return Parent.TryGet(name, out value);
        value = null;
        return false;
    }

    public object? Get(string name) => TryGet(name, out object? value) ? value : null;

    public bool Contains(string name) => TryGet(name, out _);

    public void Set(string name, object? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        value = RuntimeValues.Normalize(value);
        for (VariableScope? scope = this; scope is not null; scope = scope.Parent)
        {
            lock (scope._sync)
            {
                if (scope._values.ContainsKey(name))
                {
                    scope._values[name] = value;
                    return;
                }
            }
        }
        lock (_sync)
            _values[name] = value;
    }

    /// <summary>Copy of every visible variable, locals winning over globals.</summary>
    public IReadOnlyDictionary<string, object?> Snapshot()
    {
        Dictionary<string, object?> result = Parent is null ? new(StringComparer.Ordinal) : new(Parent.Snapshot(), StringComparer.Ordinal);
        lock (_sync)
        {
            foreach ((string name, object? value) in _values)
                result[name] = value;
        }
        return result;
    }
}
