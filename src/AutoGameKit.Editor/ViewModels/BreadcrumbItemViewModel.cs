namespace AutoGameKit.Editor.ViewModels;

/// <summary>One level of the breadcrumb: the project graph (<see cref="Module"/> null) or a module.</summary>
public sealed record BreadcrumbItemViewModel(string Title, string? Module);
