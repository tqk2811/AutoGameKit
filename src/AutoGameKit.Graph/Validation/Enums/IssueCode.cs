using AutoGameKit.Graph.Validation.Attributes;

namespace AutoGameKit.Graph.Validation.Enums;

/// <summary>Kind of validation issue. Codes are stable so the Editor and MCP clients can react to them.</summary>
public enum IssueCode
{
    /// <summary>Node type is not registered (plugin missing?).</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    UnknownCommandType,

    /// <summary>Command is not allowed in this graph level (for example a tap in the project graph).</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    NodeNotAllowedHere,

    /// <summary>Node id empty or used twice in the same graph.</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    InvalidNodeId,

    /// <summary>Edge from or to a node that does not exist.</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    DanglingEdge,

    /// <summary>Edge on a branch the source command does not declare.</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    UnknownBranch,

    /// <summary>Two edges on the same branch of the same node.</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    DuplicateEdge,

    /// <summary>Branch without edge (except branches whose unconnected state means stuck, like timeout).</summary>
    [IssueInfo(IssueSeverity.Warning)]
    UnconnectedBranch,

    /// <summary>Required parameter has no value and no default.</summary>
    [IssueInfo(IssueSeverity.Error)]
    MissingParameter,

    /// <summary>Parameter value does not match the parameter kind.</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    InvalidParameterValue,

    /// <summary>Node sets a parameter its command does not declare.</summary>
    [IssueInfo(IssueSeverity.Warning)]
    UnknownParameter,

    /// <summary>A module parameter names a module that does not exist.</summary>
    [IssueInfo(IssueSeverity.Error)]
    ModuleNotFound,

    /// <summary>The graph has no entry node.</summary>
    [IssueInfo(IssueSeverity.Error)]
    MissingEntry,

    /// <summary>The graph has more than one entry node.</summary>
    [IssueInfo(IssueSeverity.Error)]
    MultipleEntries,

    /// <summary>A cycle from which no edge leads out: Runtime would loop forever.</summary>
    [IssueInfo(IssueSeverity.Error)]
    LoopWithoutExit,

    /// <summary>Node cannot be reached from the entry node.</summary>
    [IssueInfo(IssueSeverity.Warning)]
    UnreachableNode,

    /// <summary>Module name cannot be a file name.</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    InvalidModuleName,

    /// <summary>Module outputs empty, duplicated, or listing the implicit <c>stuck</c>.</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    InvalidModuleOutputs,

    /// <summary>A return node inside a module returns a result the module does not declare.</summary>
    [IssueInfo(IssueSeverity.Error)]
    ReturnResultNotDeclared,

    /// <summary>Variable name not an identifier, or declared twice in the same scope.</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    InvalidVariable,

    /// <summary>A variable parameter names a variable not declared by the module or the project.</summary>
    [IssueInfo(IssueSeverity.Warning)]
    VariableNotDeclared,

    /// <summary>Template path is absolute or leaves the project folder.</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    InvalidAssetPath,

    /// <summary>Template file does not exist in the project folder.</summary>
    [IssueInfo(IssueSeverity.Warning)]
    AssetNotFound,

    /// <summary>A command definition threw while listing the branches of a node or validating it (plugin bug); the node is not trusted.</summary>
    [IssueInfo(IssueSeverity.Error, blocking: true)]
    CommandValidationFailed,

    /// <summary>Issue reported by a plugin's own check.</summary>
    [IssueInfo(IssueSeverity.Warning)]
    Custom,
}
