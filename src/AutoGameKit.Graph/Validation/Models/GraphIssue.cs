using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Helpers;

namespace AutoGameKit.Graph.Validation.Models;

/// <summary>
/// One validation issue. Value equality (all fields) lets the document tell which issues an edit
/// introduced.
/// </summary>
public sealed record GraphIssue
{
    public required IssueCode Code { get; init; }

    public required IssueSeverity Severity { get; init; }

    /// <summary>Module the issue is in; null for the project graph and project-level settings.</summary>
    public string? Module { get; init; }

    public string? NodeId { get; init; }

    public string? Branch { get; init; }

    public string? Parameter { get; init; }

    /// <summary>English description for logs and MCP clients; the Editor may localize by <see cref="Code"/>.</summary>
    public required string Message { get; init; }

    public bool IsBlocking => IssueCodes.IsBlocking(Code);

    public static GraphIssue Create(IssueCode code, string message, string? module = null, string? nodeId = null,
        string? branch = null, string? parameter = null)
        => new()
        {
            Code = code,
            Severity = IssueCodes.GetSeverity(code),
            Module = module,
            NodeId = nodeId,
            Branch = branch,
            Parameter = parameter,
            Message = message,
        };

    public override string ToString()
    {
        string where = (Module is null ? "project" : $"module '{Module}'") + (NodeId is null ? "" : $", node '{NodeId}'");
        return $"{Severity} {Code} ({where}): {Message}";
    }
}
