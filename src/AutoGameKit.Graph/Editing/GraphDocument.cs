using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Editing.Enums;
using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage;
using AutoGameKit.Graph.Validation;
using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Editing;

/// <summary>
/// The one editable copy of an open project, shared by the Editor and the MCP server.
/// <list type="bullet">
/// <item>Every change is an <see cref="IGraphEdit"/> run through <see cref="Execute"/>: applied,
/// validated with the shared <see cref="GraphValidator"/>, and rolled back when it introduces a
/// blocking issue (dangling edge, wrong parameter type...). Non-blocking issues (branch not
/// connected yet) are only reported.</item>
/// <item>One undo/redo history for everybody, so the Editor can undo an agent's change. Each
/// do/undo/redo is recorded with its author and time.</item>
/// <item>Thread-safe: MCP calls come from other threads than the Editor UI. All access to the model
/// goes through the document lock.</item>
/// </list>
/// <para>
/// <see cref="Changed"/> is raised after the lock is released, on the thread that made the change.
/// Changes from two threads may be notified out of order: compare <see cref="GraphChangedEventArgs.Revision"/>
/// with <see cref="Revision"/> and re-read the document instead of assuming the order. A WPF handler
/// should post to its dispatcher (<c>BeginInvoke</c>).
/// </para>
/// <para>Ownership: the document works on its own copy of the project passed in; it holds no resource.</para>
/// </summary>
public sealed class GraphDocument
{
    private readonly Lock _lock = new();
    private readonly ProjectModel _project;
    private readonly GraphValidator _validator;
    private readonly GraphEditContext _context;
    private readonly TimeProvider _timeProvider;
    private readonly Stack<HistoryEntry> _undo = new();
    private readonly Stack<HistoryEntry> _redo = new();
    private readonly List<EditRecord> _history = [];
    private ValidationReport _report;
    private long _revision;
    private long _nextEntryId = 1;
    private long _savedEntryId;

    /// <param name="project">Copied: later changes to this instance do not reach the document.</param>
    /// <param name="validator">The validator shared with every other editing path.</param>
    /// <param name="folder">Where <see cref="Save()"/> writes; null for a document not saved yet.</param>
    /// <param name="timeProvider">Clock of the history; <see cref="TimeProvider.System"/> by default.</param>
    public GraphDocument(ProjectModel project, GraphValidator validator, ProjectFolder? folder = null, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _project = project.Clone();
        _context = new GraphEditContext { Project = _project, Registry = validator.Registry };
        _timeProvider = timeProvider ?? TimeProvider.System;
        Folder = folder;
        _report = _validator.Validate(_project);
    }

    /// <summary>Opens a project folder, validating template paths against the files in it.</summary>
    public static GraphDocument Open(ProjectFolder folder, CommandRegistry registry, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return new GraphDocument(folder.Load(), new GraphValidator(registry, folder.AssetExists), folder, timeProvider);
    }

    /// <summary>Raised after every applied do, undo or redo. See the class remarks about threads.</summary>
    public event EventHandler<GraphChangedEventArgs>? Changed;

    public ProjectFolder? Folder { get; private set; }

    public CommandRegistry Registry => _validator.Registry;

    /// <summary>Increases with every applied do, undo and redo.</summary>
    public long Revision
    {
        get { lock (_lock) return _revision; }
    }

    /// <summary>Validation of the current state.</summary>
    public ValidationReport Report
    {
        get { lock (_lock) return _report; }
    }

    public bool CanUndo
    {
        get { lock (_lock) return _undo.Count > 0; }
    }

    public bool CanRedo
    {
        get { lock (_lock) return _redo.Count > 0; }
    }

    /// <summary>Description of the edit <see cref="Undo"/> would revert, or null.</summary>
    public string? UndoDescription
    {
        get { lock (_lock) return _undo.TryPeek(out HistoryEntry? entry) ? entry.Edit.Description : null; }
    }

    public string? RedoDescription
    {
        get { lock (_lock) return _redo.TryPeek(out HistoryEntry? entry) ? entry.Edit.Description : null; }
    }

    /// <summary>True when the state differs from the last save (or load).</summary>
    public bool IsDirty
    {
        get { lock (_lock) return CurrentEntryId() != _savedEntryId; }
    }

    /// <summary>Copy of the change history, oldest first.</summary>
    public IReadOnlyList<EditRecord> History
    {
        get { lock (_lock) return [.. _history]; }
    }

    /// <summary>
    /// Runs <paramref name="reader"/> on the live model under the lock. The reader must not change the
    /// model nor keep references to it after returning; use <see cref="Snapshot"/> for that.
    /// </summary>
    public T Read<T>(Func<ProjectModel, T> reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        lock (_lock)
            return reader(_project);
    }

    /// <summary>Deep copy of the current project, free to keep and change.</summary>
    public ProjectModel Snapshot() => Read(x => x.Clone());

    /// <summary>Applies an edit unless it fails or introduces a blocking validation issue.</summary>
    public EditResult Execute(IGraphEdit edit, EditAuthor author)
    {
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentNullException.ThrowIfNull(author);
        EditResult result;
        GraphChangedEventArgs? changed = null;
        lock (_lock)
        {
            try
            {
                edit.Apply(_context);
            }
            catch (GraphEditException ex)
            {
                return new EditResult { Applied = false, Error = ex.Message, Report = _report };
            }

            ValidationReport after = _validator.Validate(_project);
            HashSet<GraphIssue> before = [.. _report.Issues];
            List<GraphIssue> introduced = after.Issues.Where(x => x.IsBlocking && !before.Contains(x)).ToList();
            if (introduced.Count > 0)
            {
                edit.Revert(_context);
                return new EditResult
                {
                    Applied = false,
                    Error = "The edit was rejected by validation.",
                    RejectedBy = introduced,
                    Report = _report,
                };
            }

            _undo.Push(new HistoryEntry(_nextEntryId++, edit));
            _redo.Clear();
            changed = Commit(EditAction.Do, edit, author, after);
            result = new EditResult { Applied = true, Record = changed.Record, Report = after };
        }
        Changed?.Invoke(this, changed);
        return result;
    }

    /// <summary>Reverts the last applied edit, whoever made it.</summary>
    public EditResult Undo(EditAuthor author) => Step(author, _undo, _redo, EditAction.Undo);

    public EditResult Redo(EditAuthor author) => Step(author, _redo, _undo, EditAction.Redo);

    /// <summary>Saves to <see cref="Folder"/>.</summary>
    public void Save()
    {
        ProjectFolder folder = Folder ?? throw new InvalidOperationException("The document has no folder; use Save(folder).");
        Save(folder);
    }

    /// <summary>Saves to <paramref name="folder"/>, which becomes <see cref="Folder"/>.</summary>
    public void Save(ProjectFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        // Writing under the lock keeps the saved files and IsDirty consistent with one state.
        lock (_lock)
        {
            folder.Save(_project);
            Folder = folder;
            _savedEntryId = CurrentEntryId();
        }
    }

    private EditResult Step(EditAuthor author, Stack<HistoryEntry> from, Stack<HistoryEntry> to, EditAction action)
    {
        ArgumentNullException.ThrowIfNull(author);
        EditResult result;
        GraphChangedEventArgs changed;
        lock (_lock)
        {
            if (!from.TryPop(out HistoryEntry? entry))
                return new EditResult { Applied = false, Error = $"Nothing to {action.ToString().ToLowerInvariant()}.", Report = _report };

            // Undo and redo return to states that were accepted before, so they are not rejected;
            // the new report still shows their issues.
            if (action == EditAction.Undo)
                entry.Edit.Revert(_context);
            else
                entry.Edit.Apply(_context);
            to.Push(entry);

            ValidationReport after = _validator.Validate(_project);
            changed = Commit(action, entry.Edit, author, after);
            result = new EditResult { Applied = true, Record = changed.Record, Report = after };
        }
        Changed?.Invoke(this, changed);
        return result;
    }

    private GraphChangedEventArgs Commit(EditAction action, IGraphEdit edit, EditAuthor author, ValidationReport report)
    {
        _revision++;
        _report = report;
        EditRecord record = new()
        {
            Revision = _revision,
            Action = action,
            Description = edit.Description,
            Author = author,
            Timestamp = _timeProvider.GetUtcNow(),
        };
        _history.Add(record);
        return new GraphChangedEventArgs(record, report);
    }

    // Id of the edit that produced the current state; 0 for the loaded state.
    private long CurrentEntryId() => _undo.TryPeek(out HistoryEntry? entry) ? entry.Id : 0;

    private sealed record HistoryEntry(long Id, IGraphEdit Edit);
}
