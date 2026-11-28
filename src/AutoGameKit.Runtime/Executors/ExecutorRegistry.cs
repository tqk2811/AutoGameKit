using System.Collections.Concurrent;
using System.Reflection;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Compilation;
using AutoGameKit.Runtime.Interfaces;

namespace AutoGameKit.Runtime.Executors;

/// <summary>
/// Executors by command type id, the runtime half of <see cref="Graph.Commands.CommandRegistry"/>.
/// Thread-safe. The flow commands (<c>flow.entry</c>, <c>flow.return</c>, <c>flow.callModule</c>) are run by
/// the engine itself and need no executor.
/// </summary>
public sealed class ExecutorRegistry
{
    /// <summary>Command types the engine runs itself.</summary>
    public static IReadOnlySet<string> EngineCommands { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        EntryCommand.Id,
        ReturnCommand.Id,
        CallModuleCommand.Id,
    };

    private readonly ConcurrentDictionary<string, ICommandExecutor> _executors = new(StringComparer.Ordinal);

    public IReadOnlyList<ICommandExecutor> Executors
        => _executors.Values.OrderBy(x => x.TypeId, StringComparer.Ordinal).ToList();

    /// <summary>Adds an executor; registering the same executor type twice is a no-op, another type for the same id throws.</summary>
    public void Register(ICommandExecutor executor)
    {
        ArgumentNullException.ThrowIfNull(executor);
        if (string.IsNullOrWhiteSpace(executor.TypeId))
            throw new ArgumentException($"{executor.GetType().FullName} has an empty TypeId.", nameof(executor));
        if (EngineCommands.Contains(executor.TypeId))
            throw new ArgumentException($"'{executor.TypeId}' is run by the engine and cannot have an executor.", nameof(executor));
        ICommandExecutor current = _executors.GetOrAdd(executor.TypeId, executor);
        if (!ReferenceEquals(current, executor) && current.GetType() != executor.GetType())
            throw new InvalidOperationException($"Command type '{executor.TypeId}' already has executor {current.GetType().FullName}.");
    }

    /// <summary>
    /// Registers every public, non-abstract <see cref="ICommandExecutor"/> of <paramref name="assembly"/> with a
    /// parameterless constructor (same rule as <see cref="Graph.Commands.CommandRegistry.RegisterAssembly"/>).
    /// Returns how many types were found.
    /// </summary>
    public int RegisterAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        List<Type> types = assembly.GetExportedTypes()
            .Where(x => x is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false }
                && typeof(ICommandExecutor).IsAssignableFrom(x)
                && x.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(x => x.FullName, StringComparer.Ordinal)
            .ToList();
        foreach (Type type in types)
            Register((ICommandExecutor)Activator.CreateInstance(type)!);
        return types.Count;
    }

    public bool TryGet(string typeId, out ICommandExecutor executor) => _executors.TryGetValue(typeId, out executor!);

    public bool Contains(string typeId) => _executors.ContainsKey(typeId);

    /// <summary>Command types used by <paramref name="project"/> that have no executor, sorted.</summary>
    public IReadOnlyList<string> FindMissing(CompiledProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return project.Modules.Values.Prepend(project.Graph)
            .SelectMany(x => x.Nodes.Values)
            .Select(x => x.Node.Type)
            .Where(x => !EngineCommands.Contains(x) && !_executors.ContainsKey(x))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Throws when a node of <paramref name="project"/> has no executor: checked before any device moves.</summary>
    public void EnsureCovers(CompiledProject project)
    {
        IReadOnlyList<string> missing = FindMissing(project);
        if (missing.Count > 0)
            throw new InvalidOperationException($"No executor for command type(s): {string.Join(", ", missing)}.");
    }
}
