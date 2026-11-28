namespace AutoGameKit.Editor.Services;

/// <summary>An agent (MCP) change was refused because the Editor is asking the user about the project or closing it.</summary>
public sealed class EditorBusyException()
    : InvalidOperationException("The editor is busy (asking the user about the project, or closing): try again later.");
