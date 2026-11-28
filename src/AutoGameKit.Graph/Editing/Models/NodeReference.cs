namespace AutoGameKit.Graph.Editing.Models;

/// <summary>A node of the project graph (<paramref name="Module"/> null) or of a module.</summary>
public sealed record NodeReference(string? Module, string NodeId);
