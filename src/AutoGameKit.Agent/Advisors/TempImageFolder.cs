namespace AutoGameKit.Agent.Advisors;

/// <summary>A private temp folder holding the screenshot handed to a CLI advisor; deleted on dispose.</summary>
internal sealed class TempImageFolder : IDisposable
{
    public TempImageFolder(string? root, ReadOnlyMemory<byte> png)
    {
        Directory = Path.Combine(root ?? Path.Combine(Path.GetTempPath(), "AutoGameKit.Agent"), Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        ImagePath = Path.Combine(Directory, "screen.png");
        File.WriteAllBytes(ImagePath, png.ToArray());
    }

    public string Directory { get; }

    public string ImagePath { get; }

    public void Dispose()
    {
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
