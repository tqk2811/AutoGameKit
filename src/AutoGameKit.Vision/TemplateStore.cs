using System.Collections.Concurrent;
using System.Drawing;
using System.Text.Json;
using AutoGameKit.Vision.Models;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;

namespace AutoGameKit.Vision;

/// <summary>
/// Loads template images from a project folder (<c>assets/</c>) and their crop metadata (<c>crops/</c>),
/// and caches them, including the resized copies made for other screen resolutions.
/// <para>
/// Thread-safe: devices running in parallel share one store; each image is loaded once.
/// Cached images are read-only, so callers must not modify what they get.
/// </para>
/// </summary>
public sealed class TemplateStore : IDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<string, Lazy<Image<Bgr, byte>>> _images = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<CropMetadata?>> _crops = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _disposed;

    /// <param name="projectDirectory">Script project folder containing <c>assets/</c> and <c>crops/</c>.</param>
    public TemplateStore(string projectDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(projectDirectory);
        string root = Path.GetFullPath(projectDirectory);
        AssetsDirectory = Path.Combine(root, "assets");
        CropsDirectory = Path.Combine(root, "crops");
    }

    /// <summary>Folder holding template images.</summary>
    public string AssetsDirectory { get; }

    /// <summary>Folder holding crop metadata and the original screenshots.</summary>
    public string CropsDirectory { get; }

    /// <summary>Crop metadata of a template, or null when <c>crops/&lt;path&gt;.json</c> does not exist.</summary>
    public CropMetadata? GetCropMetadata(string templatePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string jsonPath = ResolveUnder(CropsDirectory, templatePath + ".json");
        return _crops.GetOrAdd(jsonPath, p => new Lazy<CropMetadata?>(() => LoadCrop(p))).Value;
    }

    /// <summary>
    /// Removes a template (all sizes) and its crop metadata from the cache, e.g. after the Editor re-cropped it.
    /// Call it only while no search uses the template: the removed images are disposed.
    /// </summary>
    public void Invalidate(string templatePath)
    {
        string imagePath = ResolveUnder(AssetsDirectory, templatePath);
        foreach (string key in _images.Keys.Where(k => k.StartsWith(imagePath + "|", StringComparison.OrdinalIgnoreCase)))
        {
            if (_images.TryRemove(key, out Lazy<Image<Bgr, byte>>? removed) && removed.IsValueCreated)
                removed.Value.Dispose();
        }
        _crops.TryRemove(ResolveUnder(CropsDirectory, templatePath + ".json"), out _);
    }

    /// <summary>Original size of a template image.</summary>
    internal Size GetSize(string templatePath) => GetImage(templatePath, null).Size;

    /// <summary>Template image, resized to <paramref name="size"/> when given. Shared: do not modify or dispose.</summary>
    internal Image<Bgr, byte> GetImage(string templatePath, Size? size)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string imagePath = ResolveUnder(AssetsDirectory, templatePath);
        Image<Bgr, byte> original = _images.GetOrAdd(imagePath + "|", _ => new Lazy<Image<Bgr, byte>>(() => LoadImage(imagePath))).Value;
        if (size is not { } target || target == original.Size)
            return original;

        string key = $"{imagePath}|{target.Width}x{target.Height}";
        return _images.GetOrAdd(key, _ => new Lazy<Image<Bgr, byte>>(() => original.Resize(target.Width, target.Height, Inter.Area))).Value;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (Lazy<Image<Bgr, byte>> image in _images.Values)
        {
            if (image.IsValueCreated)
                image.Value.Dispose();
        }
        _images.Clear();
        _crops.Clear();
    }

    private static Image<Bgr, byte> LoadImage(string fullPath)
    {
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Template image not found.", fullPath);
        // Load through GDI+ from memory: works with any path (unicode, long) and does not lock the file.
        using MemoryStream stream = new(File.ReadAllBytes(fullPath));
        using Bitmap bitmap = new(stream);
        return bitmap.ToImage<Bgr, byte>();
    }

    private static CropMetadata? LoadCrop(string fullPath)
    {
        if (!File.Exists(fullPath))
            return null;
        using FileStream stream = File.OpenRead(fullPath);
        return JsonSerializer.Deserialize<CropMetadata>(stream, _jsonOptions)
            ?? throw new InvalidDataException($"Crop metadata '{fullPath}' is empty.");
    }

    /// <summary>Full path of a project-relative path, refusing paths that escape the folder.</summary>
    private static string ResolveUnder(string directory, string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        if (Path.IsPathRooted(relativePath))
            throw new ArgumentException($"Template path '{relativePath}' must be relative to the project.", nameof(relativePath));
        string full = Path.GetFullPath(Path.Combine(directory, relativePath));
        if (!full.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Template path '{relativePath}' points outside '{directory}'.", nameof(relativePath));
        return full;
    }
}
