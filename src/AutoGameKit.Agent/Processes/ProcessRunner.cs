using System.Diagnostics;
using System.Text;

namespace AutoGameKit.Agent.Processes;

/// <summary>Default <see cref="IProcessRunner"/>: redirected pipes read concurrently (no pipe deadlock), kill tree on timeout/cancel.</summary>
public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var startInfo = new ProcessStartInfo
        {
            FileName = spec.FileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        if (spec.WorkingDirectory is not null)
            startInfo.WorkingDirectory = spec.WorkingDirectory;
        foreach (string argument in spec.Arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        Task<string> stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(spec.Timeout);
        bool timedOut = false;
        try
        {
            if (spec.StandardInput is not null)
            {
                try
                {
                    await process.StandardInput.WriteAsync(spec.StandardInput.AsMemory(), timeout.Token).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // The child closed its stdin early (it does not read it, or read enough): not an error,
                    // the process keeps running and its exit code is what matters.
                }
            }

            CloseStandardInput(process);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Only timeout and cancellation kill the child.
            Kill(process);
            if (cancellationToken.IsCancellationRequested)
                throw new OperationCanceledException(cancellationToken);
            timedOut = true;
        }

        string output = await stdout.ConfigureAwait(false);
        string error = await stderr.ConfigureAwait(false);
        return new ProcessResult
        {
            ExitCode = process.HasExited ? process.ExitCode : -1,
            StandardOutput = output,
            StandardError = error,
            TimedOut = timedOut,
        };
    }

    private static void CloseStandardInput(Process process)
    {
        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // Flushing into a pipe the child already closed.
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }
}
