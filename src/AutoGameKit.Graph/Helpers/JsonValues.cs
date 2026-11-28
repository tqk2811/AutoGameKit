using System.Text.Json;

namespace AutoGameKit.Graph.Helpers;

/// <summary>
/// Creates the <see cref="JsonElement"/> values stored in parameters, settings and variable
/// defaults. The elements do not depend on a <see cref="JsonDocument"/> left to dispose, so the
/// immutable model can keep them.
/// </summary>
public static class JsonValues
{
    public static JsonElement From<T>(T value) => JsonSerializer.SerializeToElement(value);

    public static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
