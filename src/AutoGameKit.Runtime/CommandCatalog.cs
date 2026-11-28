using System.Reflection;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Runtime.Executors;

namespace AutoGameKit.Runtime;

/// <summary>
/// The command definitions (for the Editor, validation, compilation) and their executors (for running),
/// loaded together: a command plugin is one assembly with both, registered with <see cref="RegisterAssembly"/>.
/// A type may implement both interfaces (as the built-in commands do, see <see cref="Commands.RuntimeCommand"/>).
/// </summary>
public sealed class CommandCatalog
{
    public CommandCatalog(CommandRegistry commands, ExecutorRegistry executors)
    {
        Commands = commands ?? throw new ArgumentNullException(nameof(commands));
        Executors = executors ?? throw new ArgumentNullException(nameof(executors));
    }

    public CommandRegistry Commands { get; }

    public ExecutorRegistry Executors { get; }

    /// <summary>The flow commands of Graph plus every built-in command of Runtime.</summary>
    public static CommandCatalog CreateDefault()
    {
        CommandCatalog catalog = new(CommandRegistry.CreateDefault(), new ExecutorRegistry());
        catalog.RegisterAssembly(typeof(CommandCatalog).Assembly);
        return catalog;
    }

    /// <summary>Registers the definitions and the executors of <paramref name="assembly"/> (a command plugin).</summary>
    public void RegisterAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        Commands.RegisterAssembly(assembly);
        Executors.RegisterAssembly(assembly);
    }
}
