using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity.Tracker;

/// <summary>A module file (MOD, S3M, XM, IT, MPTM) as a tab: everything can be seen and heard, and nothing is written. Editing begins with "Make it editable".</summary>
public sealed class TrackerModuleDocument : UserControl, IStudioDocument, IBinaryViewer
{
    /// <summary>Initializes a new instance of the <see cref="TrackerModuleDocument"/> class.</summary>
    /// <param name="session">The project.</param>
    /// <param name="path">The full path of the file, inside the project.</param>
    /// <param name="editable">Makes a text of it and opens that.</param>
    /// <param name="sound">Where it sounds; null for the output of the Studio.</param>
    public TrackerModuleDocument(StudioSession session, string path, Func<Task> editable, ITrackerOutput? sound = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        Path = path;
        View = new TrackerView(TrackerHosts.OfModule(session, session.RelativePath(path), editable), sound);
        View.StatusChanged += line => StatusChanged?.Invoke(line);
        AutomationProperties.SetName(this, "Module " + System.IO.Path.GetFileName(path));
        Content = View;
    }

    /// <summary>Gets the tracker.</summary>
    public TrackerView View { get; }

    /// <inheritdoc/>
    public DocumentPlace Place { get; set; }

    /// <inheritdoc/>
    public string Path { get; }

    /// <inheritdoc/>
    public string Text => string.Empty;

    /// <inheritdoc/>
    public bool Dirty => false;

    /// <inheritdoc/>
    public IReadOnlyList<Diagnostic> Diagnostics => [];

    /// <inheritdoc/>
    public event Action? DirtyChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public event Action<string>? StatusChanged;

    /// <summary>Whether a file opens here, by its name; the content decides when it is read.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for the extensions of modules.</returns>
    public static bool Is(string path) =>
        Ample.Tracker.TrackerFormats.Extensions.Contains(System.IO.Path.GetExtension(path ?? string.Empty), StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public Task SaveAsync()
    {
        StatusChanged?.Invoke(System.IO.Path.GetFileName(Path) + " is the original file: there is nothing to save.");
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Undo() => StatusChanged?.Invoke("Nothing to undo.");

    /// <inheritdoc/>
    public void Redo() => StatusChanged?.Invoke("Nothing to redo.");

    /// <inheritdoc/>
    public void GoToLine(int line, int col)
    {
    }

    /// <inheritdoc/>
    public void ApplyEditorSettings(EditorSettings settings)
    {
    }

    /// <inheritdoc/>
    public void ApplyReduxSettings(ReduxSettings settings)
    {
    }

    /// <inheritdoc/>
    public void FlushRedux()
    {
    }

    /// <inheritdoc/>
    public bool KeepDraft() => true;

    /// <inheritdoc/>
    public void DiscardChanges()
    {
    }

    /// <inheritdoc/>
    public void RestoreDraft(string text)
    {
    }

    /// <inheritdoc/>
    public void RestoreText(string text, string description) => StatusChanged?.Invoke(System.IO.Path.GetFileName(Path) + " is the original file and is not changed.");

    /// <inheritdoc/>
    public void MarkSaved(string text)
    {
    }

    /// <inheritdoc/>
    public bool Revert() => false;

    /// <inheritdoc/>
    public void DiscardDraft(RecoveryDraft draft)
    {
    }

    /// <inheritdoc/>
    public void ShowReplace() => View.Do("find");

    /// <inheritdoc/>
    public bool RunEditorCommand(string id) => false;

    /// <inheritdoc/>
    public void Close() => View.Close();
}
