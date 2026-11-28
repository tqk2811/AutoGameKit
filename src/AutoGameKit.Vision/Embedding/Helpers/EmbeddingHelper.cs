namespace AutoGameKit.Vision.Embedding.Helpers;

/// <summary>Vector math for embeddings.</summary>
public static class EmbeddingHelper
{
    /// <summary>Cosine similarity in [-1, 1]; 0 when either vector is all zeros.</summary>
    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length)
            throw new ArgumentException($"Vector lengths differ ({a.Length} vs {b.Length}).", nameof(b));
        double dot = 0, normA = 0, normB = 0;
        for (int i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        return normA == 0 || normB == 0 ? 0 : (float)(dot / Math.Sqrt(normA * normB));
    }

    /// <summary>Scales the vector to length 1 in place (left as is when all zeros).</summary>
    public static void Normalize(Span<float> vector)
    {
        double sum = 0;
        foreach (float x in vector)
            sum += x * x;
        if (sum == 0)
            return;
        float inverse = (float)(1 / Math.Sqrt(sum));
        for (int i = 0; i < vector.Length; i++)
            vector[i] *= inverse;
    }
}
