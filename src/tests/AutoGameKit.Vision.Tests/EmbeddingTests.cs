using System.Drawing;
using System.Security.Cryptography;
using AutoGameKit.Vision.Embedding;
using AutoGameKit.Vision.Embedding.Helpers;
using AutoGameKit.Vision.Embedding.Models;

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

        float[] tensor = ClipImageEmbedder.Preprocess(image);

        const int plane = ClipImageEmbedder.InputSize * ClipImageEmbedder.InputSize;
        Assert.Equal(3 * plane, tensor.Length);
        int center = 112 * ClipImageEmbedder.InputSize + 112;
        Assert.Equal((1f - 0.48145466f) / 0.26862954f, tensor[center], 3);
        Assert.Equal((0f - 0.4578275f) / 0.26130258f, tensor[plane + center], 3);
        // Near the left edge of the crop there is no blue: the blue sides were cut off.
        // (A few pixels in: bicubic resampling may bleed one source pixel across the crop border.)
        int nearEdge = 112 * ClipImageEmbedder.InputSize + 6;
        Assert.Equal((0f - 0.40821073f) / 0.27577711f, tensor[2 * plane + nearEdge], 2);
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

        using ClipImageEmbedder embedder = await ClipImageEmbedder.CreateAsync(cache, model, TestContext.Current.CancellationToken);
        using Bitmap screen = TestProject.Noise(320, 240, seed: 30);
        using Bitmap brighter = Brighten(screen);
        using Bitmap other = new(320, 240);
        using (Graphics graphics = Graphics.FromImage(other))
        {
            graphics.Clear(Color.White);
            graphics.FillEllipse(Brushes.DarkGreen, 60, 40, 200, 160);
        }

        float[] a = embedder.Embed(screen);
        float[] b = embedder.Embed(brighter);
        float[] c = embedder.Embed(other);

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

    private sealed class StaticHandler(byte[] content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
    }
}
