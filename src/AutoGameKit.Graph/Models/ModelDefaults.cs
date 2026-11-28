using System.Collections.Immutable;
using System.Text.Json;

namespace AutoGameKit.Graph.Models;

/// <summary>Shared empty values of the model records.</summary>
internal static class ModelDefaults
{
    /// <summary>Empty map sorted by ordinal key, so saved files do not depend on the culture.</summary>
    public static readonly ImmutableSortedDictionary<string, JsonElement> EmptyJsonMap
        = ImmutableSortedDictionary.Create<string, JsonElement>(StringComparer.Ordinal);

    /// <summary>Same entries, re-sorted by ordinal key when <paramref name="value"/> uses another comparer.</summary>
    public static ImmutableSortedDictionary<string, JsonElement> Normalize(ImmutableSortedDictionary<string, JsonElement>? value)
        => value is null ? EmptyJsonMap : value.WithComparers(StringComparer.Ordinal);
}
