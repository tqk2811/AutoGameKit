namespace AutoGameKit.Vision.Embedding.Models;

/// <summary>An ONNX model downloaded on first use, pinned by URL and SHA-256.</summary>
/// <param name="FileName">File name in the model cache folder.</param>
/// <param name="Url">Download URL; pin it to a fixed revision so the hash stays valid.</param>
/// <param name="Sha256">Expected SHA-256 of the file, lowercase hex.</param>
/// <param name="Size">Expected size in bytes.</param>
public sealed record OnnxModelDescriptor(string FileName, Uri Url, string Sha256, long Size);
