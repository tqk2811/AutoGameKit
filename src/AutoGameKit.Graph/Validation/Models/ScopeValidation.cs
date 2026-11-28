using System.Collections.Immutable;
using System.Text.Json;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Validation.Models;

/// <summary>Issues of one validation scope and the inputs they were computed from.</summary>
/// <param name="Subject">The <see cref="GraphModel"/> of the project graph, or the <see cref="ModuleModel"/>; compared by reference.</param>
/// <param name="ProjectVariables">Project variables when checked (variable references); compared by reference.</param>
/// <param name="ProjectSettings">Project settings when checked (a plugin check may read them); compared by reference.</param>
internal sealed record ScopeValidation(object Subject, ImmutableArray<VariableDefinition> ProjectVariables,
    ImmutableSortedDictionary<string, JsonElement> ProjectSettings, IReadOnlyList<GraphIssue> Issues);
