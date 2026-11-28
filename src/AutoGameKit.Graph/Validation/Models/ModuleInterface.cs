using System.Collections.Immutable;

namespace AutoGameKit.Graph.Validation.Models;

/// <summary>
/// What other graphs see of a module: its name and outputs. Equality compares the name ordinally
/// and the outputs array by reference (<see cref="ImmutableArray{T}"/> equality).
/// </summary>
internal readonly record struct ModuleInterface(string Name, ImmutableArray<string> Outputs);
