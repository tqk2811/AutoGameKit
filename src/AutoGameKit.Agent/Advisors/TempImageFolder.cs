namespace AutoGameKit.Agent.Advisors;

/// <summary>
/// A private temp folder holding the screenshot handed to a CLI advisor; deleted on dispose (with a few short
/// retries, since a just-killed CLI may still hold the PNG). Creating one also removes sibling folders older than
/// <see cref="StaleAge"/>, left behind by a crash or a delete that kept failing.
/// </summary>
internal sealed class TempImageFolder : IDisposable
{
    internal static readonly TimeSpan StaleAge = TimeSpan.FromHours(1);
    private const int DeleteAttempts = 5;
    private static readonly TimeSpan DeleteRetryDelay = TimeSpan.FromMilliseconds(100);

    public TempImageFolder(string? root, ReadOnlyMemory<byte> png)
    {
        string parent = root ?? Path.Combine(Path.GetTempPath(), "AutoGameKit.Agent");
        DeleteStaleFolders(parent, DateTime.UtcNow - StaleAge);
        Directory = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        ImagePath = Path.Combine(Directory, "screen.png");
        File.WriteAllBytes(ImagePath, png.ToArray());
    }

    public string Directory { get; }

    public string ImagePath { get; }

    public void Dispose()
    {
        for (int attempt = 1; attempt <= DeleteAttempts; attempt++)
        {
            if (TryDelete(Directory))
                return;
            if (attempt < DeleteAttempts)
                Thread.Sleep(DeleteRetryDelay);
        }
        // Still locked: the next TempImageFolder removes it once it is stale.
    }

    /// <summary>Removes the 32-hex-char folders of <paramref name="parent"/> last written before <paramref name="olderThanUtc"/>.</summary>
    internal static void DeleteStaleFolders(string parent, DateTime olderThanUtc)
    {
        if (!System.IO.Directory.Exists(parent))
            return;
        try
        {
            foreach (string folder in System.IO.Directory.EnumerateDirectories(parent))
            {
                // Only our own folders (Guid "N" names), never something else the root happens to hold.
                if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out _))
                    continue;
                if (System.IO.Directory.GetLastWriteTimeUtc(folder) < olderThanUtc)
                    TryDelete(folder);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool TryDelete(string folder)
    {
        try
        {
            if (System.IO.Directory.Exists(folder))
                System.IO.Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
