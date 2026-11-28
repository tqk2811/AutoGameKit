namespace AutoGameKit.Qdrant.Hosting.Helpers;

/// <summary>
/// Cross-process lock on one project: a lock file held open with <see cref="FileShare.None"/>. Unlike a named
/// <see cref="Mutex"/> it is not tied to a thread, so it can be held across <c>await</c>. The OS closes the handle
/// when the holder dies, so a crash never leaves the project locked. The file itself stays (harmless).
/// </summary>
internal sealed class ProjectFileLock : IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly FileStream _stream;

    private ProjectFileLock(FileStream stream) => _stream = stream;

    public static async Task<ProjectFileLock> AcquireAsync(string path, TimeSpan timeout, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var started = DateTime.UtcNow;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new ProjectFileLock(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
            }
            catch (IOException) when (DateTime.UtcNow - started < timeout)
            {
                // Held by another host (this process or another one).
            }
            catch (IOException ex)
            {
                throw new TimeoutException($"Another tool kept the Qdrant start lock {path} for more than {timeout.TotalSeconds:0} s.", ex);
            }

            await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
        }
    }

    public void Dispose() => _stream.Dispose();
}
