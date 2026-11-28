using System.Collections.Concurrent;
using System.Drawing;
using System.Text.Json;
using AutoGameKit.Vision.Models;
using Emgu.CV;
using Emgu.CV.Structure;

namespace AutoGameKit.Vision;

/// <summary>
/// Loads template images from a project folder (<c>assets/</c>) and their crop metadata (<c>crops/</c>),
/// and caches them, including the resized / grayscale copies made for other screen resolutions.
/// <para>
/// Thread-safe: devices running in parallel share one store; each image is loaded once.
/// Searches use images through leases, so <see cref="Invalidate"/> and <see cref="Dispose"/> may run while
/// searches are in progress: an image leaves the cache at once but is disposed only after its last search ends.
/// </para>
/// </summary>
public sealed partial class TemplateStore : IDisposable
{
    /// <summary>Default for the number of derived copies kept per template.</summary>
    public const int DefaultMaxVariantsPerTemplate = 8;

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<string, TemplateEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CropMetadata> _crops = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _maxVariantsPerTemplate;
    private volatile bool _disposed;

    /// <param name="projectDirectory">Script project folder containing <c>assets/</c> and <c>crops/</c>.</param>
    /// <param name="maxVariantsPerTemplate">
    /// Derived copies (other sizes, grayscale) kept per template; the least recently used one is dropped beyond it.
    /// </param>
    public TemplateStore(string projectDirectory, int maxVariantsPerTemplate = DefaultMaxVariantsPerTemplate)
    {
        ArgumentException.ThrowIfNullOrEmpty(projectDirectory);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxVariantsPerTemplate);
        string root = Path.GetFullPath(projectDirectory);
        AssetsDirectory = Path.Combine(root, "assets");
        CropsDirectory = Path.Combine(root, "crops");
        _maxVariantsPerTemplate = maxVariantsPerTemplate;
    }

    /// <summary>Folder holding template images.</summary>
    public string AssetsDirectory { get; }

    /// <summary>Folder holding crop metadata and the original screenshots.</summary>
    public string CropsDirectory { get; }

    /// <summary>
    /// Crop metadata of a template, or null when <c>crops/&lt;path&gt;.json</c> does not exist.
    /// Only found metadata is cached: a file created later is read on the next call.
    /// </summary>
    public CropMetadata? GetCropMetadata(string templatePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string jsonPath = ResolveUnder(CropsDirectory, templatePath + ".json");
        if (_crops.TryGetValue(jsonPath, out CropMetadata? cached))
            return cached;
        CropMetadata? loaded = LoadCrop(jsonPath);
        return loaded is null ? null : _crops.GetOrAdd(jsonPath, loaded);
    }

    /// <summary>
    /// Removes a template (all sizes) and its crop metadata from the cache, e.g. after the Editor re-cropped it.
    /// Safe while searches use the template: they finish on the old image, which is disposed afterwards.
    /// </summary>
    public void Invalidate(string templatePath)
    {
        string imagePath = ResolveUnder(AssetsDirectory, templatePath);
        if (_entries.TryRemove(imagePath, out TemplateEntry? removed))
            removed.Close();
        _crops.TryRemove(ResolveUnder(CropsDirectory, templatePath + ".json"), out _);
    }

    /// <summary>Original size of a template image.</summary>
    internal Size GetSize(string templatePath)
    {
        string imagePath = ResolveUnder(AssetsDirectory, templatePath);
        while (true)
        {
            if (GetEntry(imagePath).TryGetSize() is { } size)
                return size;
        }
    }

    /// <summary>
    /// Lease on the template image at <paramref name="size"/>, in grayscale when <paramref name="gray"/>.
    /// The image is <see cref="Image{TColor, TDepth}"/> of <see cref="Bgr"/> or <see cref="Gray"/> bytes.
    /// Dispose the lease when the search is done; never modify the image.
    /// <para>
    /// <paramref name="variantsNeeded"/> is how many derived copies of this template the caller keeps in use
    /// (scale steps x coarse x grayscale): the template keeps at least that many, whatever the configured limit,
    /// so one search does not evict its own copies. 0 asks for nothing beyond the limit.
    /// </para>
    /// </summary>
    internal TemplateLease Acquire(string templatePath, Size size, bool gray, int variantsNeeded = 0)
    {
        string imagePath = ResolveUnder(AssetsDirectory, templatePath);
        while (true)
        {
            // Null: the entry was invalidated between the lookup and the lease; the next lookup gets a fresh one.
            if (GetEntry(imagePath).TryAcquire(new VariantKey(size, gray), variantsNeeded) is { } lease)
                return lease;
        }
    }

    /// <summary>Number of derived copies cached for a template (tests).</summary>
    internal int GetVariantCount(string templatePath)
        => _entries.TryGetValue(ResolveUnder(AssetsDirectory, templatePath), out TemplateEntry? entry) ? entry.VariantCount : 0;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (string key in _entries.Keys)
        {
            if (_entries.TryRemove(key, out TemplateEntry? entry))
                entry.Close();
        }
        _crops.Clear();
    }

    private TemplateEntry GetEntry(string imagePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        TemplateEntry entry = _entries.GetOrAdd(imagePath, p => new TemplateEntry(p, _maxVariantsPerTemplate));
        if (_disposed)
        {
            // Added after Dispose emptied the cache: do not leak it.
            entry.Close();
            ObjectDisposedException.ThrowIf(true, this);
        }
        return entry;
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
