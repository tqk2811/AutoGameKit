using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using AutoGameKit.Vision.Embedding.Helpers;
using AutoGameKit.Vision.Embedding.Interfaces;
using AutoGameKit.Vision.Embedding.Models;
using Microsoft.ML.OnnxRuntime;

namespace AutoGameKit.Vision.Embedding;

/// <summary>
/// CLIP image encoder running locally on ONNX Runtime (CPU).
/// <para>Thread-safe: <see cref="InferenceSession.Run(RunOptions, IReadOnlyCollection{string}, IReadOnlyCollection{OrtValue}, IReadOnlyCollection{string})"/>
/// may be called concurrently on one session.</para>
/// </summary>
public sealed class ClipImageEmbedder : IImageEmbedder, IDisposable
{
    /// <summary>CLIP input side length.</summary>
    internal const int InputSize = 224;

    private static readonly float[] _mean = [0.48145466f, 0.4578275f, 0.40821073f];
    private static readonly float[] _std = [0.26862954f, 0.26130258f, 0.27577711f];

    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly string _outputName;

    /// <param name="modelPath">CLIP vision encoder ONNX file (see <see cref="ClipModels"/>).</param>
    /// <param name="options">Session options (threads, execution provider); null uses the defaults.</param>
    public ClipImageEmbedder(string modelPath, SessionOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(modelPath);
        _session = options is null ? new InferenceSession(modelPath) : new InferenceSession(modelPath, options);
        _inputName = _session.InputMetadata.Keys.First();
        // Xenova exports name the projected output "image_embeds"; other exports may only have one output.
        _outputName = _session.OutputMetadata.ContainsKey("image_embeds") ? "image_embeds" : _session.OutputMetadata.Keys.First();
        int[] dimensions = _session.OutputMetadata[_outputName].Dimensions;
        Dimension = dimensions[^1] > 0 ? dimensions[^1] : throw new InvalidDataException($"Output '{_outputName}' has no fixed embedding size.");
    }

    public int Dimension { get; }

    /// <summary>Downloads the model into the cache when needed, then loads it.</summary>
    /// <param name="model">Model to use; null uses <see cref="ClipModels.VitBasePatch32Quantized"/>.</param>
    public static async Task<ClipImageEmbedder> CreateAsync(ModelCache cache, OnnxModelDescriptor? model = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cache);
        string path = await cache.EnsureAsync(model ?? ClipModels.VitBasePatch32Quantized, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new ClipImageEmbedder(path);
    }

    public float[] Embed(Bitmap image)
    {
        ArgumentNullException.ThrowIfNull(image);
        float[] pixels = Preprocess(image);
        using OrtValue input = OrtValue.CreateTensorValueFromMemory(pixels, [1, 3, InputSize, InputSize]);
        using RunOptions runOptions = new();
        using IDisposableReadOnlyCollection<OrtValue> outputs = _session.Run(runOptions, [_inputName], [input], [_outputName]);

        float[] embedding = outputs[0].GetTensorDataAsSpan<float>()[..Dimension].ToArray();
        EmbeddingHelper.Normalize(embedding);
        return embedding;
    }

    public void Dispose() => _session.Dispose();

    /// <summary>
    /// CLIP preprocessing: resize the shorter side to 224 and center-crop (done in one bicubic draw),
    /// then normalise each RGB channel. Returns the tensor data laid out [3, 224, 224].
    /// </summary>
    internal static float[] Preprocess(Bitmap image)
    {
        int side = Math.Min(image.Width, image.Height);
        Rectangle source = new((image.Width - side) / 2, (image.Height - side) / 2, side, side);

        using Bitmap resized = new(InputSize, InputSize, PixelFormat.Format24bppRgb);
        using (Graphics graphics = Graphics.FromImage(resized))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using ImageAttributes attributes = new();
            attributes.SetWrapMode(WrapMode.TileFlipXY); // no dark fringe at the borders
            graphics.DrawImage(image, new Rectangle(0, 0, InputSize, InputSize), source.X, source.Y, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
        }

        const int plane = InputSize * InputSize;
        float[] tensor = new float[3 * plane];
        BitmapData data = resized.LockBits(new Rectangle(0, 0, InputSize, InputSize), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            byte[] row = new byte[InputSize * 3];
            for (int y = 0; y < InputSize; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                for (int x = 0; x < InputSize; x++)
                {
                    int index = y * InputSize + x;
                    // 24bppRgb is stored B, G, R.
                    tensor[index] = (row[x * 3 + 2] / 255f - _mean[0]) / _std[0];
                    tensor[plane + index] = (row[x * 3 + 1] / 255f - _mean[1]) / _std[1];
                    tensor[2 * plane + index] = (row[x * 3] / 255f - _mean[2]) / _std[2];
                }
            }
        }
        finally
        {
            resized.UnlockBits(data);
        }
        return tensor;
    }
}
