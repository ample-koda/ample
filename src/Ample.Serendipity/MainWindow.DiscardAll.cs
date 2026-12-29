using System.IO;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>Discard all changes: every changed file as in the newest checkpoint, after a question, and the way back.</summary>
public partial class MainWindow
{
    private IReadOnlyList<DiscardedFile> discarded = [];

    // Now is null for a file that was removed
    private sealed record DiscardedFile(string Path, string Full, string Saved, string? Now);

    private void KeepDiscarded(IReadOnlyList<DiscardedFile> files)
    {
        discarded = files;
        if (files.Count == 0) SourceControlView.ShowUndoDiscard(false);   // with files, the read of the changes that follows shows it
    }

    // the button is there while a click would bring something back: a file that is something else now, also on another branch, stays as it is
    private async Task ShowUndoDiscardAsync()
    {
        IReadOnlyList<DiscardedFile> files = discarded;
        Dictionary<string, string> open = new(StringComparer.OrdinalIgnoreCase);
        foreach (IStudioDocument doc in OpenDocuments()) open[doc.Path] = doc.Text;
        bool possible = await Task.Run(() => files.Any(f => IsStillSaved(f, open)));
        if (ReferenceEquals(files, discarded)) SourceControlView.ShowUndoDiscard(possible);
    }

    private static bool IsStillSaved(DiscardedFile file, Dictionary<string, string> open)
    {
        if (file.Now is not null && open.TryGetValue(file.Full, out string? text)) return text == file.Saved;
        try
        {
            return File.Exists(file.Full) && AtomicFile.ReadShared(file.Full) == file.Saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;   // not readable just now: the click itself says what is wrong
        }
    }

    /// <summary>Puts every changed file back as it is in the newest checkpoint, after a question. New files stay.</summary>
    /// <returns>When it is done or given up.</returns>
    internal async Task DiscardAllChangesAsync()
    {
        if (RefusedInLook("Discard all changes") || session is not { } current) return;
        // read here and not taken from the panel, which can show an older reading
        IReadOnlyList<WorkingChange> onDisk = await Task.Run(() => current.WorkingChangesAsync(CancellationToken.None));
        if (!ReferenceEquals(session, current)) return;
        IReadOnlyList<ChangeRow> rows = SourceControlModel.Rows(onDisk, OpenDocuments().Where(d => d.Dirty).Select(d => current.RelativePath(d.Path)));
        List<DiscardedFile> back = [];
        List<string> left = [.. rows.Where(r => !r.HasOlder).Select(r => r.Path)];
        foreach (ChangeRow row in rows.Where(r => r.HasOlder))
        {
            (string? saved, string now) = await ReadBothAsync(current, row.Path);
            if (IsText(saved) && IsText(now))   // Undo discard writes the text of now back, so that one must be whole too
            {
                back.Add(new DiscardedFile(row.Path, ProjectPathRules.Resolve(current.ProjectRoot, row.Path), saved!, row.Kind == WorkingChangeKind.Deleted ? null : now));
            }
            else
            {
                left.Add(row.Path);
            }
        }

        if (!ReferenceEquals(session, current)) return;
        if (back.Count == 0)
        {
            Say("There is no changed file with an older version.");
            return;
        }

        IReadOnlyList<DialogLine> shown = [.. back.Select(f => new DialogLine(f.Path, f.Now is null ? "removed" : "changed"))];
        if (FilesDialog.DiscardAll(shown, left).Ask(this) != 0 || !ReferenceEquals(session, current)) return;
        List<DiscardedFile> done = [];
        List<string> failed = [];
        await current.ReplaceFilesAsync(
            async () =>
            {
                foreach (DiscardedFile file in back)
                {
                    if (await PutAsync(file.Full, file.Now, file.Saved, "Discarded the changes since the newest checkpoint.")) done.Add(file);
                    else failed.Add(file.Path);
                }
            },
            "Discarded all changes");
        if (!ReferenceEquals(session, current)) return;
        KeepDiscarded(done);
        Say(failed.Count == 0 ? $"Discarded the changes in {Files(done.Count)}." : $"Not discarded, the file changed meanwhile or cannot be written: {string.Join(", ", failed)}.",
            failed.Count == 0 ? ToastKind.Info : ToastKind.Error);
        ReadChangesSoon();
    }

    /// <summary>Brings back what <see cref="DiscardAllChangesAsync"/> took away. A file that changed since stays as it is.</summary>
    /// <returns>When it is done.</returns>
    internal async Task UndoDiscardAllAsync()
    {
        if (RefusedInLook("Undo discard") || session is not { } current || discarded.Count == 0) return;
        IReadOnlyList<DiscardedFile> files = discarded;
        List<DiscardedFile> left = [];
        await current.ReplaceFilesAsync(
            async () =>
            {
                foreach (DiscardedFile file in files)
                {
                    if (!await PutAsync(file.Full, file.Saved, file.Now, "Brought the discarded changes back.")) left.Add(file);
                }
            },
            "Brought the discarded changes back");
        if (!ReferenceEquals(session, current)) return;
        KeepDiscarded(left);
        Say(left.Count == 0 ? $"The changes in {Files(files.Count)} are back." : $"Not brought back, the file changed since: {string.Join(", ", left.Select(f => f.Path))}.",
            left.Count == 0 ? ToastKind.Info : ToastKind.Error);
        ReadChangesSoon();
    }

    private static bool IsText(string? text) => text is not null && !text.Contains('\0', StringComparison.Ordinal) && !text.Contains('\uFFFD', StringComparison.Ordinal);

    private static string Files(int count) => count == 1 ? "1 file" : FormattableString.Invariant($"{count} files");

    // writes a text over the one that is known to be there (null: no file); false when something else is there now, and then nothing is written
    private async Task<bool> PutAsync(string full, string? known, string? wanted, string description)
    {
        IStudioDocument? doc = OpenDocuments().FirstOrDefault(d => string.Equals(d.Path, full, StringComparison.OrdinalIgnoreCase));
        if (doc is not null && known is not null && wanted is not null)
        {
            if (doc.Text != known) return false;
            doc.RestoreText(wanted, description);
            return doc.Text == wanted && await TrySaveCurrentAsync(doc);
        }

        try
        {
            bool there = File.Exists(full);
            if (there != (known is not null) || (there && await File.ReadAllTextAsync(full) != known)) return false;
            if (wanted is null)
            {
                File.Delete(full);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                AtomicFile.WriteNew(full, new System.Text.UTF8Encoding(false).GetBytes(wanted), overwrite: there);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
