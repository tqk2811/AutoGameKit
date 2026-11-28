namespace AutoGameKit.Runtime.Interfaces;

/// <summary>
/// Runs one command type. The matching <see cref="Graph.Commands.Interfaces.ICommandDefinition"/> (same
/// <see cref="TypeId"/>) only declares parameters and branches; this is the part that acts on the device.
/// <para>
/// One instance serves every session at once (sessions run in parallel on many devices): keep no
/// per-run state in fields, use <see cref="CommandContext"/> instead.
/// </para>
/// </summary>
public interface ICommandExecutor
{
    /// <summary>The command type this executor runs.</summary>
    string TypeId { get; }

    /// <summary>Runs the node and returns the id of the branch to follow.</summary>
    Task<string> ExecuteAsync(CommandContext context);
}
