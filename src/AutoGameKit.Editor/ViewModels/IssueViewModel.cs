using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Editor.ViewModels;

/// <summary>A row of the issues panel; double-click goes to the node.</summary>
public sealed class IssueViewModel(GraphIssue issue)
{
    public GraphIssue Issue { get; } = issue;

    public bool IsError => Issue.Severity == IssueSeverity.Error;

    public string Severity => Issue.IsBlocking ? "Error (blocking)" : Issue.Severity.ToString();

    public string Where => (Issue.Module ?? "<project>") + (Issue.NodeId is null ? "" : "/" + Issue.NodeId);

    public string Message => $"{Issue.Code}: {Issue.Message}";
}
