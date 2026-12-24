using System.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// The open files and the recovery drafts of one project around an act that replaces the files on the disk (another branch, a promote, a restored backup): what
/// is not saved, how it is saved or put aside, and how the open files show the new texts. Runs on the UI thread.
/// </summary>
/// <param name="session">The project.</param>
public sealed class OpenProjectFiles(StudioSession session)
{
    private readonly Dictionary<string, (long Length, DateTime At)> binaries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the open documents of the window.</summary>
    public required Func<IEnumerable<IStudioDocument>> Open { get; init; }

    /// <summary>Gets how a document is saved; false when it was not.</summary>
    public required Func<IStudioDocument, Task<bool>> Save { get; init; }

    /// <summary>Gets how a document is closed.</summary>
    public required Func<IStudioDocument, Task> Close { get; init; }

    /// <summary>Gets how a file is opened (the full path).</summary>
    public required Func<string, Task> OpenFile { get; init; }

    /// <summary>Gets what is told the text that is in the file of a document now, so a check for changes by other programs knows it.</summary>
    public required Action<IStudioDocument, string> Loaded { get; init; }

    /// <summary>Gets whether this is still the project of the window.</summary>
    public Func<bool> StillOpen { get; init; } = () => true;

    /// <summary>Lists the work that is not saved: the open files with changes, and the drafts of the others.</summary>
    /// <returns>The work.</returns>
    public IReadOnlyList<UnsavedItem> Unsaved() => UnsavedWork.Find(Dirty().Select(d => session.RelativePath(d.Path)), session.Drafts.All(), Read);

    /// <summary>Saves every open file with changes.</summary>
    /// <returns>True when none has changes any more.</returns>
    public async Task<bool> SaveAsync()
    {
        foreach (IStudioDocument doc in Dirty())
        {
            if (!await Save(doc)) return false;
        }

        return Dirty().Count == 0;
    }

    /// <summary>Puts the open files with changes back to their saved text; Undo and AMPLE Redux keep what was there.</summary>
    public void Revert()
    {
        foreach (IStudioDocument doc in Dirty())
        {
            doc.FlushRedux();   // what was typed last is a step of its own before the saved text comes back
            doc.Revert();
        }
    }

    /// <summary>Writes a draft into its file and removes the draft.</summary>
    /// <param name="draft">The draft.</param>
    /// <returns>When it is written.</returns>
    public async Task WriteDraftAsync(RecoveryDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        string full = ProjectPathRules.Resolve(session.ProjectRoot, draft.Path);   // the path comes from a file in the Studio's folder: checked like any other
        if (OpenOf(full) is { } doc)
        {
            doc.RestoreDraft(draft.Text);
            if (!await Save(doc)) throw new IOException($"The draft of {draft.Path} could not be saved.");
            return;
        }

        await session.SaveFileAsync(full, draft.Text);
        session.Drafts.Delete(draft.Path);
    }

    /// <summary>Removes a draft; its text goes to AMPLE Redux first.</summary>
    /// <param name="draft">The draft.</param>
    public void DiscardDraft(RecoveryDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (Mine().FirstOrDefault(d => session.RelativePath(d.Path) == draft.Path) is { } doc)
        {
            doc.DiscardDraft(draft);
            return;
        }

        string before = Read(draft.Path) ?? string.Empty;
        session.Redux.Record(new ReduxStep(
            ReduxKind.Draft, draft.Path, "Discarded a recovery draft", Guid.NewGuid().ToString("N"), 0, before, draft.Text, DateTimeOffset.UtcNow));
        session.Drafts.Delete(draft.Path);
    }

    /// <summary>Notes the binary files that are shown, right before the files are replaced: a viewer reads its file once.</summary>
    public void WillChange()
    {
        binaries.Clear();
        foreach (IStudioDocument doc in Mine().Where(d => d is IBinaryViewer)) binaries[doc.Path] = Stamp(doc.Path);
    }

    /// <summary>
    /// Shows the files as they are on the disk now. A text that differs is loaded as one change (Undo brings the text before it back, as a change that is not
    /// saved); the tab of a file that is not there any more closes.
    /// </summary>
    /// <param name="description">What the change is called.</param>
    /// <returns>The files whose tab closed.</returns>
    public async Task<IReadOnlyList<string>> ReloadAsync(string description)
    {
        List<string> closed = [];
        foreach (IStudioDocument doc in Mine())
        {
            if (!StillOpen()) break;
            bool gone = !File.Exists(doc.Path);
            if (doc is IBinaryViewer && !gone)
            {
                if (binaries.TryGetValue(doc.Path, out (long Length, DateTime At) before) && before == Stamp(doc.Path)) continue;
                await Close(doc);
                await OpenFile(doc.Path);
                continue;
            }

            string? disk = gone ? null : await File.ReadAllTextAsync(doc.Path);
            switch (ReloadRules.Decide(disk, doc.Text, doc.Dirty))
            {
                case ReloadStep.Close:
                    closed.Add(session.RelativePath(doc.Path));
                    doc.FlushRedux();
                    doc.MarkSaved(doc.Text);   // its file is gone on purpose: no question about saving it
                    await Close(doc);
                    continue;
                case ReloadStep.Load:
                    doc.FlushRedux();
                    doc.RestoreText(disk!, description);
                    doc.MarkSaved(disk!);
                    break;
                case ReloadStep.MarkSaved:
                    doc.MarkSaved(disk!);
                    break;
                default:
                    break;
            }

            Loaded(doc, disk!);
            (doc as SongDocument)?.CheckAgain();   // also when its text stays: the modules it reads can be other ones
        }

        return closed;
    }

    /// <summary>Reads a file of the project.</summary>
    /// <param name="path">The project path.</param>
    /// <returns>The text, or null when it is not there or cannot be read.</returns>
    public string? Read(string path)
    {
        try
        {
            string full = ProjectPathRules.Resolve(session.ProjectRoot, path);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return null;   // not readable counts as changed: the person decides
        }
    }

    private static (long Length, DateTime At) Stamp(string path)
    {
        FileInfo file = new(path);
        return file.Exists ? (file.Length, file.LastWriteTimeUtc) : default;
    }

    // a file from outside the project is never touched by an act of the history
    private List<IStudioDocument> Mine() => [.. Open().Where(d => ProjectPathRules.RelativeOf(session.ProjectRoot, d.Path) is not null)];

    private List<IStudioDocument> Dirty() => [.. Mine().Where(d => d.Dirty)];

    private IStudioDocument? OpenOf(string full) => Mine().FirstOrDefault(d => string.Equals(Path.GetFullPath(d.Path), full, StringComparison.OrdinalIgnoreCase));
}
