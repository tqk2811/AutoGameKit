namespace AutoGameKit.Qdrant.Launcher;

/// <summary>Finds <c>src/</c> (the folder holding <c>AutoGameKit.slnx</c>) so default paths do not depend on the output folder.</summary>
internal static class SourceRootLocator
{
    private const string MarkerFileName = "AutoGameKit.slnx";

    public static string? Find()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, MarkerFileName)))
                    return directory.FullName;
            }
        }

        return null;
    }
}
