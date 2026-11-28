using System.Collections.Immutable;
using System.Text.Json;

namespace AutoGameKit.Graph.Tests.Fakes;

internal static class ModelDefaultsForTests
{
    public static readonly ImmutableSortedDictionary<string, JsonElement> EmptyMap
        = ImmutableSortedDictionary.Create<string, JsonElement>(StringComparer.Ordinal);
}
