using System.Drawing;

namespace AutoGameKit.Vision.Embedding.Interfaces;

/// <summary>
/// Turns an image into a vector so similar screens can be looked up (situation store, RAG).
/// Implementations must be thread-safe.
/// </summary>
public interface IImageEmbedder
{
    /// <summary>Length of the vectors returned by <see cref="Embed"/>.</summary>
    int Dimension { get; }

    /// <summary>L2-normalised embedding of the image: cosine similarity is a plain dot product.</summary>
    float[] Embed(Bitmap image);
}
