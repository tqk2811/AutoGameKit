using AutoGameKit.Vision.Embedding.Models;

namespace AutoGameKit.Vision.Embedding;

/// <summary>
/// CLIP ViT-B/32 image encoders exported to ONNX (Hugging Face <c>Xenova/clip-vit-base-patch32</c>),
/// pinned to revision <c>6b7c5237</c>. Input <c>pixel_values</c> [N,3,224,224], output <c>image_embeds</c> [N,512].
/// </summary>
public static class ClipModels
{
    private const string _baseUrl = "https://huggingface.co/Xenova/clip-vit-base-patch32/resolve/6b7c523703ae26e39be4b03774966f8571c7f523/onnx/";

    /// <summary>Full precision, about 352 MB.</summary>
    public static readonly OnnxModelDescriptor VitBasePatch32 = new(
        "clip-vit-base-patch32-vision.onnx",
        new Uri(_baseUrl + "vision_model.onnx"),
        "fd6e1402a588279d1723c7534d4bcba5bc0b14b47dfab0e46f8c47b8270d7d40",
        351685709);

    /// <summary>8-bit quantized, about 89 MB, nearly the same embeddings. The default.</summary>
    public static readonly OnnxModelDescriptor VitBasePatch32Quantized = new(
        "clip-vit-base-patch32-vision-quantized.onnx",
        new Uri(_baseUrl + "vision_model_quantized.onnx"),
        "583fd1110a514667812fee7d684952aaf82a99b959760c8d7dca7e0ab9839299",
        89117001);
}
