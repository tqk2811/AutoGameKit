using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Editing;
using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage;
using AutoGameKit.Runtime;

namespace AutoGameKit.Editor.Services;

/// <summary>
/// The project open in the Editor, shared by the view models and the MCP server: both edit through the same
/// <see cref="GraphDocument"/>, so every change goes through one validator and one undo history.
/// <para>
/// Thread-safe: the document reference is swapped atomically; <see cref="Changed"/> is raised on the thread that
/// made the change (an MCP request thread, or the UI thread) and UI listeners must dispatch themselves.
/// Owns the open <see cref="GraphDocument"/> (disposed on close); does not own <see cref="Catalog"/>.
/// </para>
/// </summary>
public sealed class EditorSession : IDisposable
{
    private readonly Lock _sync = new();
    private readonly Lock _agentGate = new();
    private GraphDocument? _document;
    private int _agentBlocks;

    public EditorSession(CommandCatalog catalog, EditAuthor user)
    {
        Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        User = user ?? throw new ArgumentNullException(nameof(user));
    }

    public CommandCatalog Catalog { get; }

    public CommandRegistry Registry => Catalog.Commands;

    /// <summary>Author of edits made in the Editor UI.</summary>
    public EditAuthor User { get; }

    public GraphDocument? Document => Volatile.Read(ref _document);

    /// <summary>Raised after a project was opened, created or closed (any thread).</summary>
    public event EventHandler? DocumentReplaced;

    /// <summary>Forwarded <see cref="GraphDocument.Changed"/> of the open document (any thread).</summary>
    public event EventHandler<GraphChangedEventArgs>? Changed;

    public GraphDocument RequireDocument()
        => Document ?? throw new InvalidOperationException("No project is open.");

    /// <summary>Opens the project folder <paramref name="directory"/> (must contain project.json).</summary>
    public GraphDocument Open(string directory)
    {
        ProjectFolder folder = new(directory);
        if (!folder.Exists)
            throw new FileNotFoundException($"'{folder.ProjectFilePath}' does not exist.", folder.ProjectFilePath);
        GraphDocument document = GraphDocument.Open(folder, Registry);
        Replace(document);
        return document;
    }

    /// <summary>Creates a new project in <paramref name="directory"/> (assets/, crops/, modules/ created by the save) and opens it.</summary>
    public GraphDocument Create(string directory, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ProjectFolder folder = new(directory);
        if (folder.Exists)
            throw new IOException($"'{folder.ProjectFilePath}' already exists.");
        ProjectModel project = CreateProject(name);
        folder.Save(project);
        return Open(folder.RootPath);
    }

    /// <summary>Applies <paramref name="edit"/> as the Editor user.</summary>
    public EditResult Execute(IGraphEdit edit) => RequireDocument().Execute(edit, User);

    /// <summary>True while <see cref="BlockAgentEdits"/> is held: agent changes are refused.</summary>
    public bool AgentEditsBlocked
    {
        get
        {
            lock (_agentGate)
                return _agentBlocks > 0;
        }
    }

    /// <summary>
    /// Refuses agent changes (<see cref="EditorBusyException"/>) until the result is disposed: held while the user is
    /// asked to save/discard before a project is replaced or the Editor closes, so the answer covers every change.
    /// Waits for an agent change in progress to end first. Can be nested.
    /// </summary>
    public IDisposable BlockAgentEdits()
    {
        lock (_agentGate)
            _agentBlocks++;
        return new AgentEditBlock(this);
    }

    /// <summary>
    /// Runs an agent change on the open document, unless agent changes are blocked. The change runs under the agent
    /// gate, and <see cref="BlockAgentEdits"/> waits for that gate: <paramref name="edit"/> (and any handler of
    /// <c>GraphDocument.Changed</c> it triggers) must NOT Invoke synchronously onto the UI thread, or it deadlocks
    /// with a UI thread waiting in <see cref="BlockAgentEdits"/>. Marshal with <c>BeginInvoke</c>/post instead.
    /// </summary>
    /// <exception cref="EditorBusyException">Agent changes are blocked.</exception>
    public T RunAgentEdit<T>(Func<GraphDocument, T> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        lock (_agentGate)
        {
            if (_agentBlocks > 0)
                throw new EditorBusyException();
            return edit(RequireDocument());
        }
    }

    public void Close() => Replace(null);

    public void Dispose() => Close();

    /// <summary>New project: a project graph with an entry node.</summary>
    internal static ProjectModel CreateProject(string name)
        => new()
        {
            Name = name,
            Graph = new GraphModel
            {
                Nodes = [new GraphNode { Id = "start", Type = EntryCommand.Id, Position = new NodePosition(0, 0) }],
            },
        };

    /// <summary>Number of <see cref="BlockAgentEdits"/> not released yet.</summary>
    internal int AgentEditBlocks
    {
        get
        {
            lock (_agentGate)
                return _agentBlocks;
        }
    }

    internal void ReleaseAgentEdits()
    {
        lock (_agentGate)
            _agentBlocks--;
    }

    private void Replace(GraphDocument? document)
    {
        GraphDocument? old;
        lock (_sync)
        {
            old = _document;
            if (old is not null)
                old.Changed -= OnChanged;
            if (document is not null)
                document.Changed += OnChanged;
            Volatile.Write(ref _document, document);
        }
        old?.Dispose();
        DocumentReplaced?.Invoke(this, EventArgs.Empty);
    }

    private void OnChanged(object? sender, GraphChangedEventArgs e)
    {
        // A late event of a document already replaced is dropped.
        if (ReferenceEquals(sender, Document))
            Changed?.Invoke(this, e);
    }
}
