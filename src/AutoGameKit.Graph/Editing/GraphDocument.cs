using System.Collections.Immutable;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Editing.Edits;
using AutoGameKit.Graph.Editing.Enums;
using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage;
using AutoGameKit.Graph.Validation;
using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Editing;

/// <summary>
/// The one editable project open in the tool, shared by the Editor and the MCP server.
/// <list type="bullet">
/// <item>The state is an immutable <see cref="ProjectSnapshot"/> (<see cref="Current"/>): read it
/// from any thread without locking, keep it as long as needed (Runtime runs from one).</item>
/// <item>Every change is an <see cref="IGraphEdit"/> run through <see cref="Execute"/>: a pure
/// function giving the next project, then validated with the shared <see cref="GraphValidator"/>.
/// Every edit the model can represent is committed, even when it adds blocking issues; the report
/// says what to fix and Runtime refuses to run while <see cref="ValidationReport.HasBlocking"/>.</item>
/// <item>One undo/redo history for everybody, so the Editor can undo an agent's change. Undo and
/// redo switch back to stored states; each do/undo/redo is recorded with its author and time.</item>
/// <item>Thread-safe and lock-free: an edit is applied and validated outside any lock, then the new
/// state is published with a compare-and-swap. When another change won the race the edit is
/// applied again on the newer state (edits are pure, so this is safe).</item>
/// </list>
/// <para>
/// <see cref="Changed"/> is raised after the state is published, on the thread that made the
/// change. Changes from two threads may be notified out of order: compare
/// <see cref="GraphChangedEventArgs.Revision"/> with <see cref="Current"/> instead of assuming the
/// order. A WPF handler should post to its dispatcher (<c>BeginInvoke</c>). A handler that throws
/// does not fail the change: the exception goes to <see cref="HandlerFailed"/>.
/// </para>
/// <para>
/// The document listens to <see cref="CommandRegistry.DefinitionsChanged"/> and revalidates when a
/// plugin registers commands. Dispose it to stop listening; it holds no other resource and does not
/// own the folder, the validator or the registry.
/// </para>
/// </summary>
public sealed class GraphDocument : IDisposable
{
    private readonly GraphValidator _validator;
    private readonly TimeProvider _timeProvider;
    private readonly GraphDocumentOptions _options;
    // Serializes saves so two of them never write the same files at once; edits do not take it.
    private readonly Lock _saveLock = new();
    private DocumentState _state;

    /// <param name="project">Initial state; immutable, so it is kept as is.</param>
    /// <param name="validator">The validator shared with every other editing path.</param>
    /// <param name="folder">Where <see cref="Save()"/> writes; null for a document not saved yet.</param>
    /// <param name="timeProvider">Clock of the history; <see cref="TimeProvider.System"/> by default.</param>
    /// <param name="options">Undo limit and move merging; <see cref="GraphDocumentOptions.Default"/> by default.</param>
    public GraphDocument(ProjectModel project, GraphValidator validator, ProjectFolder? folder = null,
        TimeProvider? timeProvider = null, GraphDocumentOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _options = options ?? GraphDocumentOptions.Default;
        if (_options.MaxUndoCount < 1)
            throw new ArgumentOutOfRangeException(nameof(options), _options.MaxUndoCount, "MaxUndoCount must be at least 1.");

        ProjectSnapshot initial = new() { Project = project, Report = _validator.Validate(project), Revision = 0 };
        _state = new DocumentState
        {
            Current = initial,
            Undo = [],
            Redo = ImmutableStack<HistoryEntry>.Empty,
            History = [],
            SavedProject = project,
            Folder = folder,
        };
        Registry.DefinitionsChanged += OnDefinitionsChanged;
    }

    /// <summary>Opens a project folder, validating template paths against the files in it.</summary>
    public static GraphDocument Open(ProjectFolder folder, CommandRegistry registry, TimeProvider? timeProvider = null,
        GraphDocumentOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return new GraphDocument(folder.Load(), new GraphValidator(registry, folder.AssetExists), folder, timeProvider, options);
    }

    /// <summary>Raised after every applied do, undo, redo and revalidation. See the class remarks about threads.</summary>
    public event EventHandler<GraphChangedEventArgs>? Changed;

    /// <summary>A <see cref="Changed"/> handler threw. Exceptions of these handlers are ignored.</summary>
    public event EventHandler<HandlerFailedEventArgs>? HandlerFailed;

    public CommandRegistry Registry => _validator.Registry;

    /// <summary>The current state.</summary>
    public ProjectSnapshot Current => Volatile.Read(ref _state).Current;

    public ProjectFolder? Folder => Volatile.Read(ref _state).Folder;

    public bool CanUndo => !Volatile.Read(ref _state).Undo.IsEmpty;

    public bool CanRedo => !Volatile.Read(ref _state).Redo.IsEmpty;

    /// <summary>Number of steps <see cref="Undo"/> can go back (at most <see cref="GraphDocumentOptions.MaxUndoCount"/>).</summary>
    public int UndoCount => Volatile.Read(ref _state).Undo.Count;

    /// <summary>Description of the edit <see cref="Undo"/> would revert, or null.</summary>
    public string? UndoDescription
    {
        get
        {
            ImmutableList<HistoryEntry> undo = Volatile.Read(ref _state).Undo;
            return undo.IsEmpty ? null : undo[^1].Edit.Description;
        }
    }

    public string? RedoDescription
    {
        get
        {
            ImmutableStack<HistoryEntry> redo = Volatile.Read(ref _state).Redo;
            return redo.IsEmpty ? null : redo.Peek().Edit.Description;
        }
    }

    /// <summary>True when the project differs from the last save (or from the state the document was created with).</summary>
    public bool IsDirty
    {
        get
        {
            DocumentState state = Volatile.Read(ref _state);
            return !ReferenceEquals(state.Current.Project, state.SavedProject);
        }
    }

    /// <summary>The change history, oldest first.</summary>
    public IReadOnlyList<EditRecord> History => Volatile.Read(ref _state).History;

    /// <summary>
    /// Applies an edit. Fails only when the edit throws <see cref="GraphEditException"/>; other
    /// exceptions propagate. Either way a failed edit leaves the document unchanged.
    /// </summary>
    public EditResult Execute(IGraphEdit edit, EditAuthor author)
    {
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentNullException.ThrowIfNull(author);
        while (true)
        {
            DocumentState state = Volatile.Read(ref _state);
            GraphEditContext context = new(Registry);
            ProjectModel project;
            try
            {
                project = edit.Apply(state.Current.Project, context);
            }
            catch (GraphEditException ex)
            {
                return new EditResult { Applied = false, Error = ex.Message, Snapshot = state.Current };
            }

            ValidationReport report = _validator.Validate(project, state.Current.Report);
            DateTimeOffset now = _timeProvider.GetUtcNow();
            (ProjectSnapshot snapshot, EditRecord record) = NextSnapshot(state, project, report, EditAction.Do, edit, author, now);
            HistoryEntry entry = new(edit, state.Current.Project, project, author, now);
            DocumentState next = state with
            {
                Current = snapshot,
                Undo = PushUndo(state.Undo, entry, state.Redo.IsEmpty),
                Redo = ImmutableStack<HistoryEntry>.Empty,
                History = state.History.Add(record),
            };
            if (!TryPublish(state, next))
                continue;

            Notify(new GraphChangedEventArgs(snapshot, record));
            return new EditResult
            {
                Applied = true,
                Record = record,
                Warnings = context.Warnings,
                AddedNodes = context.AddedNodes,
                IntroducedIssues = Introduced(state.Current.Report, report),
                Snapshot = snapshot,
            };
        }
    }

    /// <summary>Goes back to the state before the last applied edit, whoever made it.</summary>
    public EditResult Undo(EditAuthor author)
    {
        ArgumentNullException.ThrowIfNull(author);
        while (true)
        {
            DocumentState state = Volatile.Read(ref _state);
            if (state.Undo.IsEmpty)
                return new EditResult { Applied = false, Error = "Nothing to undo.", Snapshot = state.Current };

            HistoryEntry entry = state.Undo[^1];
            ValidationReport report = _validator.Validate(entry.Before, state.Current.Report);
            (ProjectSnapshot snapshot, EditRecord record) = NextSnapshot(state, entry.Before, report, EditAction.Undo, entry.Edit, author, _timeProvider.GetUtcNow());
            DocumentState next = state with
            {
                Current = snapshot,
                Undo = state.Undo.RemoveAt(state.Undo.Count - 1),
                Redo = state.Redo.Push(entry),
                History = state.History.Add(record),
            };
            if (TryPublish(state, next))
                return Done(state, snapshot, record);
        }
    }

    /// <summary>Goes forward to the state an undone edit produced.</summary>
    public EditResult Redo(EditAuthor author)
    {
        ArgumentNullException.ThrowIfNull(author);
        while (true)
        {
            DocumentState state = Volatile.Read(ref _state);
            if (state.Redo.IsEmpty)
                return new EditResult { Applied = false, Error = "Nothing to redo.", Snapshot = state.Current };

            HistoryEntry entry = state.Redo.Peek();
            ValidationReport report = _validator.Validate(entry.After, state.Current.Report);
            (ProjectSnapshot snapshot, EditRecord record) = NextSnapshot(state, entry.After, report, EditAction.Redo, entry.Edit, author, _timeProvider.GetUtcNow());
            DocumentState next = state with
            {
                Current = snapshot,
                Undo = TrimUndo(state.Undo.Add(entry)),
                Redo = state.Redo.Pop(),
                History = state.History.Add(record),
            };
            if (TryPublish(state, next))
                return Done(state, snapshot, record);
        }
    }

    /// <summary>
    /// Validates the current project again from scratch, for changes the document cannot see
    /// (template files added to the folder, plugins registered). Raises <see cref="Changed"/> with
    /// a null record.
    /// </summary>
    public ProjectSnapshot Revalidate()
    {
        while (true)
        {
            DocumentState state = Volatile.Read(ref _state);
            ProjectSnapshot snapshot = state.Current with
            {
                Report = _validator.Validate(state.Current.Project),
                Revision = state.Current.Revision + 1,
            };
            if (!TryPublish(state, state with { Current = snapshot }))
                continue;
            Notify(new GraphChangedEventArgs(snapshot, null));
            return snapshot;
        }
    }

    /// <summary>Stops listening to the registry. The document stays readable and editable.</summary>
    public void Dispose() => Registry.DefinitionsChanged -= OnDefinitionsChanged;

    /// <summary>Saves to <see cref="Folder"/>.</summary>
    public void Save()
    {
        ProjectFolder folder = Folder ?? throw new InvalidOperationException("The document has no folder; use Save(folder).");
        Save(folder);
    }

    /// <summary>
    /// Saves the current snapshot to <paramref name="folder"/>, which becomes <see cref="Folder"/>.
    /// Edits made while the files are written are not blocked; they leave the document dirty.
    /// </summary>
    public void Save(ProjectFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        lock (_saveLock)
        {
            ProjectModel project = Current.Project;
            folder.Save(project);
            while (true)
            {
                DocumentState state = Volatile.Read(ref _state);
                if (TryPublish(state, state with { SavedProject = project, Folder = folder }))
                    return;
            }
        }
    }

    private void OnDefinitionsChanged(object? sender, EventArgs e) => Revalidate();

    private (ProjectSnapshot Snapshot, EditRecord Record) NextSnapshot(DocumentState state, ProjectModel project,
        ValidationReport report, EditAction action, IGraphEdit edit, EditAuthor author, DateTimeOffset now)
    {
        long revision = state.Current.Revision + 1;
        EditRecord record = new()
        {
            Revision = revision,
            Action = action,
            Description = edit.Description,
            Author = author,
            Timestamp = now,
        };
        return (new ProjectSnapshot { Project = project, Report = report, Revision = revision }, record);
    }

    private EditResult Done(DocumentState before, ProjectSnapshot snapshot, EditRecord record)
    {
        Notify(new GraphChangedEventArgs(snapshot, record));
        return new EditResult
        {
            Applied = true,
            Record = record,
            IntroducedIssues = Introduced(before.Current.Report, snapshot.Report),
            Snapshot = snapshot,
        };
    }

    // Merges a move into the previous move of the same node by the same author (a drag), else pushes.
    private ImmutableList<HistoryEntry> PushUndo(ImmutableList<HistoryEntry> undo, HistoryEntry entry, bool redoEmpty)
    {
        if (redoEmpty && !undo.IsEmpty && _options.MoveMergeWindow > TimeSpan.Zero
            && entry.Edit is MoveNodeEdit move && undo[^1] is { Edit: MoveNodeEdit previousMove } previous
            && move.IsSameNode(previousMove) && previous.Author == entry.Author
            && entry.Time - previous.Time is var elapsed && elapsed >= TimeSpan.Zero && elapsed <= _options.MoveMergeWindow)
        {
            return undo.SetItem(undo.Count - 1, entry with { Before = previous.Before });
        }
        return TrimUndo(undo.Add(entry));
    }

    private ImmutableList<HistoryEntry> TrimUndo(ImmutableList<HistoryEntry> undo)
        => undo.Count > _options.MaxUndoCount ? undo.RemoveRange(0, undo.Count - _options.MaxUndoCount) : undo;

    private bool TryPublish(DocumentState expected, DocumentState next)
        => ReferenceEquals(Interlocked.CompareExchange(ref _state, next, expected), expected);

    private static IReadOnlyList<GraphIssue> Introduced(ValidationReport before, ValidationReport after)
    {
        if (after.Issues.Count == 0)
            return [];
        HashSet<GraphIssue> old = [.. before.Issues];
        return after.Issues.Where(x => !old.Contains(x)).ToList();
    }

    private void Notify(GraphChangedEventArgs change)
    {
        if (Changed is not { } handlers)
            return;
        foreach (EventHandler<GraphChangedEventArgs> handler in handlers.GetInvocationList().Cast<EventHandler<GraphChangedEventArgs>>())
        {
            try
            {
                handler(this, change);
            }
            catch (Exception ex)
            {
                ReportHandlerFailure(new HandlerFailedEventArgs(ex, change));
            }
        }
    }

    private void ReportHandlerFailure(HandlerFailedEventArgs failure)
    {
        if (HandlerFailed is not { } handlers)
            return;
        foreach (EventHandler<HandlerFailedEventArgs> handler in handlers.GetInvocationList().Cast<EventHandler<HandlerFailedEventArgs>>())
        {
            try
            {
                handler(this, failure);
            }
            catch (Exception)
            {
                // Nowhere left to report it; the change is committed and other handlers must still run.
            }
        }
    }

    /// <param name="Before">Project before the edit; the undo target.</param>
    /// <param name="After">Project the edit produced; the redo target.</param>
    private sealed record HistoryEntry(IGraphEdit Edit, ProjectModel Before, ProjectModel After, EditAuthor Author, DateTimeOffset Time);

    /// <summary>Everything the document holds, swapped as one immutable value.</summary>
    private sealed record DocumentState
    {
        public required ProjectSnapshot Current { get; init; }

        /// <summary>Oldest first; the last entry is undone first.</summary>
        public required ImmutableList<HistoryEntry> Undo { get; init; }

        public required ImmutableStack<HistoryEntry> Redo { get; init; }

        public required ImmutableList<EditRecord> History { get; init; }

        /// <summary>Project last saved or loaded; compared by reference.</summary>
        public required ProjectModel? SavedProject { get; init; }

        public required ProjectFolder? Folder { get; init; }
    }
}
