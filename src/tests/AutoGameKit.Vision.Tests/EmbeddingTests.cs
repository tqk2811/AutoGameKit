using System.Drawing;
using System.Security.Cryptography;
using AutoGameKit.Vision.Embedding;
using AutoGameKit.Vision.Embedding.Helpers;
using AutoGameKit.Vision.Embedding.Models;
using Microsoft.ML.OnnxRuntime;

namespace AutoGameKit.Vision.Tests;

public sealed class EmbeddingTests
{
    /// <summary>Set to 1 to let the model test download CLIP (~89 MB) when it is not cached yet.</summary>
    private const string _downloadVariable = "AUTOGAMEKIT_DOWNLOAD_MODELS";

    /// <summary>Optional model cache folder; defaults to <see cref="ModelCache.DefaultDirectory"/>.</summary>
    private const string _cacheVariable = "AUTOGAMEKIT_MODEL_CACHE";

    [Fact]
    public void CosineSimilarity_HandlesParallelOppositeAndZero()
    {
        Assert.Equal(1f, EmbeddingHelper.CosineSimilarity([1, 2, 3], [2, 4, 6]), 5);
        Assert.Equal(-1f, EmbeddingHelper.CosineSimilarity([1, 0], [-3, 0]), 5);
        Assert.Equal(0f, EmbeddingHelper.CosineSimilarity([0, 0], [1, 1]));
        Assert.Throws<ArgumentException>(() => EmbeddingHelper.CosineSimilarity([1], [1, 2]));
    }

    [Fact]
    public void Preprocess_CropsCenterAndNormalizesChannels()
    {
        // Wide image: left and right thirds are blue, center square is pure red.
        using Bitmap image = new(300, 100);
        using (Graphics graphics = Graphics.FromImage(image))
        {
            graphics.Clear(Color.Blue);
            graphics.FillRectangle(Brushes.Red, 100, 0, 100, 100);
        }

        using SearchImage search = new(image);
        float[] tensor = ClipImageEmbedder.Preprocess(search.Image, ClipImageEmbedder.DefaultInputSize, ClipImageEmbedder.DefaultInputSize);

        const int plane = ClipImageEmbedder.DefaultInputSize * ClipImageEmbedder.DefaultInputSize;
        Assert.Equal(3 * plane, tensor.Length);
        int center = 112 * ClipImageEmbedder.DefaultInputSize + 112;
        Assert.Equal((1f - 0.48145466f) / 0.26862954f, tensor[center], 3);
        Assert.Equal((0f - 0.4578275f) / 0.26130258f, tensor[plane + center], 3);
        // Near the left edge of the crop there is no blue: the blue sides were cut off.
        // (A few pixels in: bicubic resampling may bleed one source pixel across the crop border.)
        int nearEdge = 112 * ClipImageEmbedder.DefaultInputSize + 6;
        Assert.Equal((0f - 0.40821073f) / 0.27577711f, tensor[2 * plane + nearEdge], 2);
    }

    [Fact]
    public void Preprocess_UsesModelInputSizeForNonSquareInputs()
    {
        // A model taking 64x32 (W x H): a 200x100 image fills it exactly, left half red, right half blue.
        using Bitmap image = new(200, 100);
        using (Graphics graphics = Graphics.FromImage(image))
        {
            graphics.Clear(Color.Blue);
            graphics.FillRectangle(Brushes.Red, 0, 0, 100, 100);
        }
        using SearchImage search = new(image);

        float[] tensor = ClipImageEmbedder.Preprocess(search.Image, 64, 32);

        Assert.Equal(3 * 64 * 32, tensor.Length);
        Assert.Equal((1f - 0.48145466f) / 0.26862954f, tensor[16 * 64 + 10], 3);
        Assert.Equal((1f - 0.40821073f) / 0.27577711f, tensor[2 * 64 * 32 + 16 * 64 + 54], 3);
    }

    [Fact]
    public async Task ModelCache_TwoCachesOnOneFolderDownloadOnce()
    {
        // Two caches stand for two processes: only the lock file in the folder coordinates them.
        byte[] content = RandomNumberGenerator.GetBytes(4000);
        string hash = Convert.ToHexStringLower(SHA256.HashData(content));
        string directory = Path.Combine(Path.GetTempPath(), "AutoGameKit.Vision.Tests", Guid.NewGuid().ToString("N"));
        CountingHandler handler = new(content, TimeSpan.FromMilliseconds(300));
        using HttpClient client = new(handler);
        OnnxModelDescriptor model = new("shared.onnx", new Uri("https://example.invalid/shared"), hash, content.Length);
        CancellationToken token = TestContext.Current.CancellationToken;
        try
        {
            ModelCache first = new(directory, client);
            ModelCache second = new(directory, client);

            string[] paths = await Task.WhenAll(first.EnsureAsync(model, cancellationToken: token), second.EnsureAsync(model, cancellationToken: token));

            Assert.Equal(1, handler.Requests);
            Assert.All(paths, p => Assert.Equal(content, File.ReadAllBytes(p)));
            // Neither temporary nor lock files are left behind.
            Assert.Equal(["shared.onnx"], Directory.GetFiles(directory).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ModelCache_LockHeldByAnotherProcess_TimesOutWithLockPath()
    {
        byte[] content = RandomNumberGenerator.GetBytes(100);
        string directory = Path.Combine(Path.GetTempPath(), "AutoGameKit.Vision.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using HttpClient client = new(new StaticHandler(content));
        ModelCache cache = new(directory, client, lockTimeout: TimeSpan.FromMilliseconds(400));
        OnnxModelDescriptor model = new("locked.onnx", new Uri("https://example.invalid/locked"), Convert.ToHexStringLower(SHA256.HashData(content)), content.Length);
        string lockPath = cache.GetPath(model) + ".lock";
        try
        {
            // Stands for another process: an exclusive handle on the lock file.
            using FileStream holder = new(lockPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

            TimeoutException ex = await Assert.ThrowsAsync<TimeoutException>(
                () => cache.EnsureAsync(model, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Contains(lockPath, ex.Message);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ModelCache_UnusableLockPath_FailsFastInsteadOfWaiting()
    {
        byte[] content = RandomNumberGenerator.GetBytes(100);
        string directory = Path.Combine(Path.GetTempPath(), "AutoGameKit.Vision.Tests", Guid.NewGuid().ToString("N"));
        using HttpClient client = new(new StaticHandler(content));
        // The default 10 minute timeout must not matter: this failure is not "held by someone else".
        ModelCache cache = new(directory, client);
        OnnxModelDescriptor model = new("broken.onnx", new Uri("https://example.invalid/broken"), Convert.ToHexStringLower(SHA256.HashData(content)), content.Length);
        // A folder where the lock file should be cannot be opened as a file, and never frees up.
        Directory.CreateDirectory(cache.GetPath(model) + ".lock");
        try
        {
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(20));

            Exception ex = await Assert.ThrowsAnyAsync<Exception>(() => cache.EnsureAsync(model, cancellationToken: limit.Token));

            Assert.IsNotType<OperationCanceledException>(ex);
            Assert.IsNotType<TaskCanceledException>(ex);
            Assert.IsNotType<TimeoutException>(ex);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ModelCache_DeletesStalePartialFilesBeforeDownloading()
    {
        byte[] content = RandomNumberGenerator.GetBytes(500);
        string directory = Path.Combine(Path.GetTempPath(), "AutoGameKit.Vision.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using HttpClient client = new(new StaticHandler(content));
        ModelCache cache = new(directory, client);
        OnnxModelDescriptor model = new("fresh.onnx", new Uri("https://example.invalid/fresh"), Convert.ToHexStringLower(SHA256.HashData(content)), content.Length);
        string stale = cache.GetPath(model) + "." + Guid.NewGuid().ToString("N") + ".part";
        string other = Path.Combine(directory, "other.onnx." + Guid.NewGuid().ToString("N") + ".part");
        File.WriteAllBytes(stale, [1, 2, 3]);
        File.WriteAllBytes(other, [4, 5, 6]);
        try
        {
            await cache.EnsureAsync(model, cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(File.Exists(stale));
            Assert.True(File.Exists(other), "Temporary files of other models must stay.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ModelCache_StoresVerifiedFileAndRejectsWrongHash()
    {
        byte[] content = RandomNumberGenerator.GetBytes(1000);
        string hash = Convert.ToHexStringLower(SHA256.HashData(content));
        string directory = Path.Combine(Path.GetTempPath(), "AutoGameKit.Vision.Tests", Guid.NewGuid().ToString("N"));
        using HttpClient client = new(new StaticHandler(content));
        ModelCache cache = new(directory, client);
        CancellationToken token = TestContext.Current.CancellationToken;
        try
        {
            OnnxModelDescriptor wrong = new("bad.onnx", new Uri("https://example.invalid/bad"), new string('0', 64), content.Length);
            await Assert.ThrowsAsync<InvalidDataException>(() => cache.EnsureAsync(wrong, cancellationToken: token));
            Assert.Empty(Directory.GetFiles(directory));

            OnnxModelDescriptor good = new("good.onnx", new Uri("https://example.invalid/good"), hash, content.Length);
            string path = await cache.EnsureAsync(good, cancellationToken: token);
            Assert.Equal(content, await File.ReadAllBytesAsync(path, token));
            Assert.True(cache.IsCached(good));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Clip_SimilarScreensAreCloserThanDifferentOnes()
    {
        ModelCache cache = new(Environment.GetEnvironmentVariable(_cacheVariable), new HttpClient());
        OnnxModelDescriptor model = ClipModels.VitBasePatch32Quantized;
        Assert.SkipUnless(
            cache.IsCached(model) || Environment.GetEnvironmentVariable(_downloadVariable) == "1",
            $"CLIP model not in '{cache.Directory}'; set {_downloadVariable}=1 to download it.");

        using SessionOptions options = new() { IntraOpNumThreads = 1 };
        using ClipImageEmbedder embedder = await ClipImageEmbedder.CreateAsync(cache, model, options, TestContext.Current.CancellationToken);
        using Bitmap screen = TestProject.Noise(320, 240, seed: 30);
        using Bitmap brighter = Brighten(screen);
        using Bitmap other = new(320, 240);
        using (Graphics graphics = Graphics.FromImage(other))
        {
            graphics.Clear(Color.White);
            graphics.FillEllipse(Brushes.DarkGreen, 60, 40, 200, 160);
        }

        using SearchImage screenImage = new(screen);
        using SearchImage brighterImage = new(brighter);
        using SearchImage otherImage = new(other);
        float[] a = embedder.Embed(screenImage);
        float[] b = embedder.Embed(brighterImage);
        float[] c = embedder.Embed(otherImage);

        // Input size read from the model metadata.
        Assert.Equal(224, embedder.InputWidth);
        Assert.Equal(224, embedder.InputHeight);
        Assert.Equal(512, embedder.Dimension);
        Assert.Equal(512, a.Length);
        Assert.Equal(1f, EmbeddingHelper.CosineSimilarity(a, a), 4);
        Assert.True(EmbeddingHelper.CosineSimilarity(a, b) > EmbeddingHelper.CosineSimilarity(a, c));
    }

    private static Bitmap Brighten(Bitmap source)
    {
        Bitmap result = new(source);
        using Graphics graphics = Graphics.FromImage(result);
        using SolidBrush overlay = new(Color.FromArgb(40, Color.White));
        graphics.FillRectangle(overlay, 0, 0, result.Width, result.Height);
        return result;
    }

    private sealed class CountingHandler(byte[] content, TimeSpan delay) : HttpMessageHandler
    {
        private int _requests;

        public int Requests => _requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            await Task.Delay(delay, cancellationToken);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(content) };
        }
    }

    private sealed class StaticHandler(byte[] content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
    }
}
