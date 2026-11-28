using System.Drawing;
using AutoGameKit.Vision.Embedding.Helpers;
using AutoGameKit.Vision.Embedding.Interfaces;
using AutoGameKit.Vision.Embedding.Models;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using Microsoft.ML.OnnxRuntime;

namespace AutoGameKit.Vision.Embedding;

/// <summary>
/// CLIP image encoder running locally on ONNX Runtime (CPU by default).
/// <para>Thread-safe: <see cref="InferenceSession.Run(RunOptions, IReadOnlyCollection{string}, IReadOnlyCollection{OrtValue}, IReadOnlyCollection{string})"/>
/// may be called concurrently on one session, and images are only read.</para>
/// </summary>
public sealed class ClipImageEmbedder : IImageEmbedder, IDisposable
{
    /// <summary>CLIP input side length, used when the model leaves the input size dynamic.</summary>
    internal const int DefaultInputSize = 224;

    private static readonly float[] _mean = [0.48145466f, 0.4578275f, 0.40821073f];
    private static readonly float[] _std = [0.26862954f, 0.26130258f, 0.27577711f];

    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly string _outputName;

    /// <param name="modelPath">CLIP vision encoder ONNX file (see <see cref="ClipModels"/>).</param>
    /// <param name="options">Session options (threads, execution provider); null uses the defaults. Not disposed by the embedder.</param>
    /// <exception cref="InvalidDataException">The model does not take a float image tensor [N, 3, H, W].</exception>
    public ClipImageEmbedder(string modelPath, SessionOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(modelPath);
        _session = options is null ? new InferenceSession(modelPath) : new InferenceSession(modelPath, options);
        try
        {
            (_inputName, InputWidth, InputHeight) = ReadInput(_session);
            // Xenova exports name the projected output "image_embeds"; other exports may only have one output.
            _outputName = _session.OutputMetadata.ContainsKey("image_embeds") ? "image_embeds" : _session.OutputMetadata.Keys.First();
            int[] dimensions = _session.OutputMetadata[_outputName].Dimensions;
            Dimension = dimensions[^1] > 0 ? dimensions[^1] : throw new InvalidDataException($"Output '{_outputName}' has no fixed embedding size.");
        }
        catch
        {
            _session.Dispose();
            throw;
        }
    }

    /// <summary>Width of the image tensor the model takes.</summary>
    public int InputWidth { get; }

    /// <summary>Height of the image tensor the model takes.</summary>
    public int InputHeight { get; }

    public int Dimension { get; }

    /// <summary>Downloads the model into the cache when needed, then loads it.</summary>
    /// <param name="model">Model to use; null uses <see cref="ClipModels.VitBasePatch32Quantized"/>.</param>
    /// <param name="options">Session options (e.g. <c>IntraOpNumThreads</c> to share the CPU between devices); not disposed.</param>
    public static async Task<ClipImageEmbedder> CreateAsync(ModelCache cache, OnnxModelDescriptor? model = null, SessionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cache);
        string path = await cache.EnsureAsync(model ?? ClipModels.VitBasePatch32Quantized, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new ClipImageEmbedder(path, options);
    }

    public float[] Embed(SearchImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        float[] pixels = Preprocess(image.Image, InputWidth, InputHeight);
        using OrtValue input = OrtValue.CreateTensorValueFromMemory(pixels, [1, 3, InputHeight, InputWidth]);
        using RunOptions runOptions = new();
        using IDisposableReadOnlyCollection<OrtValue> outputs = _session.Run(runOptions, [_inputName], [input], [_outputName]);

        float[] embedding = outputs[0].GetTensorDataAsSpan<float>()[..Dimension].ToArray();
        EmbeddingHelper.Normalize(embedding);
        return embedding;
    }

    public void Dispose() => _session.Dispose();

    /// <summary>Name and size of the image input; throws when it is not a float tensor [N, 3, H, W].</summary>
    private static (string Name, int Width, int Height) ReadInput(InferenceSession session)
    {
        if (session.InputMetadata.Count != 1)
            throw new InvalidDataException($"Expected one model input, found {session.InputMetadata.Count}.");
        (string name, NodeMetadata metadata) = session.InputMetadata.First();
        int[] d = metadata.Dimensions;
        if (metadata.ElementType != typeof(float) || d.Length != 4 || (d[1] > 0 && d[1] != 3))
            throw new InvalidDataException(
                $"Input '{name}' must be a float tensor [N, 3, H, W]; it is {metadata.ElementType.Name} [{string.Join(", ", d)}].");
        return (name, d[3] > 0 ? d[3] : DefaultInputSize, d[2] > 0 ? d[2] : DefaultInputSize);
    }

    /// <summary>
    /// CLIP preprocessing: resize so the image covers <paramref name="width"/> x <paramref name="height"/> and
    /// center-crop (one bicubic resample of the centered crop), then normalise each RGB channel.
    /// Reads the shared image through a view only. Returns the tensor data laid out [3, height, width].
    /// </summary>
    internal static float[] Preprocess(Image<Bgr, byte> image, int width, int height)
    {
        double scale = Math.Max((double)width / image.Width, (double)height / image.Height);
        int cropWidth = Math.Clamp((int)Math.Round(width / scale), 1, image.Width);
        int cropHeight = Math.Clamp((int)Math.Round(height / scale), 1, image.Height);
        Rectangle source = new((image.Width - cropWidth) / 2, (image.Height - cropHeight) / 2, cropWidth, cropHeight);

        using Image<Bgr, byte> view = image.GetSubRect(source);
        using Image<Bgr, byte> resized = view.Resize(width, height, Inter.Cubic);
        byte[,,] data = resized.Data;

        int plane = width * height;
        float[] tensor = new float[3 * plane];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                // Emgu Bgr data is stored B, G, R.
                tensor[index] = (data[y, x, 2] / 255f - _mean[0]) / _std[0];
                tensor[plane + index] = (data[y, x, 1] / 255f - _mean[1]) / _std[1];
                tensor[2 * plane + index] = (data[y, x, 0] / 255f - _mean[2]) / _std[2];
            }
        }
        return tensor;
    }
}
