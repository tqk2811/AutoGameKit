using System.ComponentModel;
using System.Diagnostics;
using AutoGameKit.Android.Models;

namespace AutoGameKit.Android;

/// <summary>
/// Runs <c>adb.exe</c> with an argument list. The adb path belongs to this instance (no process wide
/// static), so providers with different adb paths can live side by side.
/// <para>
/// Arguments go through <see cref="ProcessStartInfo.ArgumentList"/>: .NET quotes each one for the
/// Windows command line, so adb gets exactly these argv entries. For <c>adb shell &lt;command&gt;</c>
/// pass the whole device command as ONE entry: adb joins the entries after <c>shell</c> with spaces
/// and hands the result to the device <c>sh</c>, so only device shell quoting is left to the caller.
/// </para>
/// <para>
/// On timeout or cancellation the adb client process is killed (that process only, not its tree: when
/// this call had to start the adb server, the server is a child of it and is shared by every device,
/// so it must survive). Output pipes still held open by such a child are abandoned after
/// <see cref="PipeDrainGrace"/> instead of blocking the call.
/// </para>
/// </summary>
internal sealed class AdbClient
{
    private static readonly TimeSpan PipeDrainGrace = TimeSpan.FromSeconds(2);

    /// <param name="adbPath">adb executable; a bare name (<c>adb.exe</c>) is looked up in PATH.</param>
    /// <param name="timeout">Upper bound of one adb run.</param>
    public AdbClient(string adbPath, TimeSpan timeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbPath);
        if (timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Must be positive.");
        AdbPath = adbPath;
        Timeout = timeout;
    }

    public string AdbPath { get; }

    public TimeSpan Timeout { get; }

    internal static ProcessStartInfo CreateStartInfo(string adbPath, IEnumerable<string> arguments)
    {
        ProcessStartInfo info = new(adbPath)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        return info;
    }

    /// <summary>Runs adb and returns its exit code and output; a non-zero exit code is not an error here.</summary>
    /// <exception cref="TimeoutException">adb did not finish within <see cref="Timeout"/>; it was killed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled; adb was killed.</exception>
    /// <exception cref="Win32Exception">adb cannot be started (not found).</exception>
    public async Task<AdbResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using Process process = new() { StartInfo = CreateStartInfo(AdbPath, arguments) };
        process.Start();
        Task<byte[]> stdout = ReadAllAsync(process.StandardOutput.BaseStream);
        Task<byte[]> stderr = ReadAllAsync(process.StandardError.BaseStream);

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            await Task.WhenAll(process.WaitForExitAsync(timeout.Token), stdout.WaitAsync(timeout.Token), stderr.WaitAsync(timeout.Token));
        }
        catch (OperationCanceledException)
        {
            KillQuietly(process);
            await WaitQuietlyAsync(process.WaitForExitAsync(), stdout, stderr);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"adb {string.Join(' ', arguments)} timed out after {Timeout} and was killed.");
        }
        finally
        {
            // Any other failure (a pipe read throwing, ...) must not leave adb running either.
            KillQuietly(process);
        }
        return new AdbResult(process.ExitCode, await stdout, System.Text.Encoding.UTF8.GetString(await stderr));
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using MemoryStream buffer = new();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static void KillQuietly(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already exited.
        }
    }

    /// <summary>Waits a short grace for the killed process and its pipes; abandons whatever is still pending.</summary>
    private static async Task WaitQuietlyAsync(params Task[] tasks)
    {
        Task all = Task.WhenAll(tasks);
        // Observe late failures of abandoned reads (the streams close when the process is disposed).
        _ = all.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
        try
        {
            await all.WaitAsync(PipeDrainGrace);
        }
        catch (Exception)
        {
        }
    }
}
