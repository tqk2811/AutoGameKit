using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Graph.Commands;

/// <summary>
/// Command definitions by type id. Built-in flow commands come from this assembly; plugins add
/// theirs with <see cref="RegisterAssembly"/> or <see cref="Register"/>. Thread-safe: plugins may
/// register while the Editor and MCP read.
/// </summary>
public sealed class CommandRegistry
{
    private readonly ConcurrentDictionary<string, ICommandDefinition> _definitions = new(StringComparer.Ordinal);

    /// <summary>A registry holding the built-in commands (<c>flow.entry</c>, <c>flow.return</c>, <c>flow.callModule</c>).</summary>
    public static CommandRegistry CreateDefault()
    {
        CommandRegistry registry = new();
        registry.RegisterAssembly(typeof(CommandRegistry).Assembly);
        return registry;
    }

    /// <summary>
    /// Raised after definitions were added (once per <see cref="RegisterAssembly"/> call), on the
    /// registering thread. Validation results depend on the definitions: <c>GraphDocument</c>
    /// listens to revalidate. Every handler runs even when one throws; the exceptions are then
    /// rethrown together as an <see cref="AggregateException"/> (the definitions stay registered).
    /// </summary>
    public event EventHandler? DefinitionsChanged;

    /// <summary>Definitions sorted by type id.</summary>
    public IReadOnlyList<ICommandDefinition> Definitions
        => _definitions.Values.OrderBy(x => x.TypeId, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Adds a definition. Registering the same definition type again is ignored; another type with
    /// a type id already taken throws, so two plugins cannot silently replace each other.
    /// </summary>
    public void Register(ICommandDefinition definition)
    {
        if (TryAdd(definition))
            OnDefinitionsChanged();
    }

    /// <summary>
    /// Registers every public, non-abstract class of <paramref name="assembly"/> that implements
    /// <see cref="ICommandDefinition"/> and has a public parameterless constructor. Definitions that
    /// need constructor arguments are registered with <see cref="Register"/> instead.
    /// </summary>
    /// <returns>Number of definition types found.</returns>
    public int RegisterAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        List<Type> types = assembly.GetExportedTypes()
            .Where(x => x is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false }
                && typeof(ICommandDefinition).IsAssignableFrom(x)
                && x.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(x => x.FullName, StringComparer.Ordinal)
            .ToList();
        bool added = false;
        Exception? failure = null;
        try
        {
            foreach (Type type in types)
                added |= TryAdd((ICommandDefinition)Activator.CreateInstance(type)!);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        // The definitions registered before the failure are kept, so listeners must hear about them.
        // The original failure is never hidden by a failing handler: both are reported together.
        if (added)
        {
            try
            {
                OnDefinitionsChanged();
            }
            catch (AggregateException handlers) when (failure is not null)
            {
                throw new AggregateException("Registering the assembly failed and a DefinitionsChanged handler failed too.",
                    [failure, .. handlers.InnerExceptions]);
            }
        }
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
        return types.Count;
    }

    public bool TryGet(string typeId, out ICommandDefinition definition)
        => _definitions.TryGetValue(typeId, out definition!);

    public ICommandDefinition Get(string typeId)
        => _definitions.TryGetValue(typeId, out ICommandDefinition? definition)
            ? definition
            : throw new KeyNotFoundException($"Command type '{typeId}' is not registered.");

    public bool Contains(string typeId) => _definitions.ContainsKey(typeId);

    // True when the definition was added; false when the same definition type was already there.
    private bool TryAdd(ICommandDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        CheckDefinition(definition);
        ICommandDefinition current = _definitions.GetOrAdd(definition.TypeId, definition);
        if (ReferenceEquals(current, definition))
            return true;
        if (current.GetType() != definition.GetType())
        {
            throw new InvalidOperationException(
                $"Command type '{definition.TypeId}' is already registered by {current.GetType().FullName}.");
        }
        return false;
    }

    private void OnDefinitionsChanged()
    {
        if (DefinitionsChanged is not { } handlers)
            return;
        List<Exception>? errors = null;
        foreach (EventHandler handler in handlers.GetInvocationList().Cast<EventHandler>())
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                (errors ??= []).Add(ex);
            }
        }
        if (errors is not null)
            throw new AggregateException("A DefinitionsChanged handler failed.", errors);
    }

    private static void CheckDefinition(ICommandDefinition definition)
    {
        string name = definition.GetType().FullName ?? definition.GetType().Name;
        if (string.IsNullOrWhiteSpace(definition.TypeId))
            throw new ArgumentException($"{name} has an empty TypeId.", nameof(definition));
        if (definition.Levels == 0)
            throw new ArgumentException($"{name} is not allowed in any graph level.", nameof(definition));

        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (ParameterDefinition parameter in definition.Parameters)
        {
            if (string.IsNullOrWhiteSpace(parameter.Name) || !names.Add(parameter.Name))
                throw new ArgumentException($"{name} has an empty or duplicate parameter '{parameter.Name}'.", nameof(definition));
            if (parameter.Kind == Enums.ParameterKind.Enum && (parameter.EnumValues is null || parameter.EnumValues.Count == 0))
                throw new ArgumentException($"{name}: enum parameter '{parameter.Name}' has no values.", nameof(definition));
        }
    }
}
