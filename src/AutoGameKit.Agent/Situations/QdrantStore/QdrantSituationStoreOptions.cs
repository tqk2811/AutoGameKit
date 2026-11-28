namespace AutoGameKit.Agent.Situations.QdrantStore;

public sealed record QdrantSituationStoreOptions
{
    /// <summary>Collection name. The embedder dimension is part of the default so switching CLIP models never mixes vectors.</summary>
    public string? CollectionName { get; init; }

    /// <summary>Embedding length (<c>IImageEmbedder.Dimension</c>).</summary>
    public required int Dimension { get; init; }

    public string ResolvedCollectionName => CollectionName ?? $"situations_{Dimension}";
}
