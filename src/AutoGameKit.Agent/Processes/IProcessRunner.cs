namespace AutoGameKit.Agent.Processes;

/// <summary>Runs an external CLI (claude, codex). Behind an interface so advisors are tested with a fake process.</summary>
public interface IProcessRunner
{
    /// <summary>
    /// Runs to completion. On timeout the process tree is killed and <see cref="ProcessResult.TimedOut"/> is set;
    /// on cancellation it is killed and <see cref="OperationCanceledException"/> is thrown.
    /// Throws <see cref="System.ComponentModel.Win32Exception"/> when the executable cannot be started.
    /// </summary>
    Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken = default);
}
