namespace Ample.Serendipity;

/// <summary>A file with work that is not in it yet: an open file with changes, or a recovery draft that was kept.</summary>
/// <param name="Path">The project path.</param>
/// <param name="Draft">The recovery draft, or null for an open file with changes.</param>
/// <param name="Conflict">True when the file changed after the draft was made (or is gone), so writing the draft would lose that change.</param>
public sealed record UnsavedItem(string Path, RecoveryDraft? Draft = null, bool Conflict = false);

/// <summary>
/// Which work is not saved, over every place that can hold it (the twin of web/lib/unsaved-work.mjs): every open file with changes, not only the one with the
/// focus, and the recovery drafts of files that are closed.
/// </summary>
public static class UnsavedWork
{
    /// <summary>Lists what is not saved, by path, every path once. A draft counts when its text is not in the file; an open file with changes has its own text.</summary>
    /// <param name="open">The project paths of the open files with changes.</param>
    /// <param name="drafts">The recovery drafts of the project.</param>
    /// <param name="read">Reads the text of a project file, or null when it is not there.</param>
    /// <returns>The work.</returns>
    public static IReadOnlyList<UnsavedItem> Find(IEnumerable<string> open, IEnumerable<RecoveryDraft> drafts, Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        Dictionary<string, UnsavedItem> found = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in open) found[path] = new UnsavedItem(path);
        foreach (RecoveryDraft draft in drafts)
        {
            if (found.ContainsKey(draft.Path)) continue;
            string? disk = read(draft.Path);
            if (string.Equals(disk, draft.Text, StringComparison.Ordinal)) continue;
            found[draft.Path] = new UnsavedItem(draft.Path, draft, disk is null || ReduxPatch.Hash(disk) != draft.BaseHash);
        }

        return [.. found.Values.OrderBy(i => i.Path, StringComparer.Ordinal)];
    }

    /// <summary>The question before the work is left behind: how many files, and which.</summary>
    /// <param name="items">The work.</param>
    /// <param name="action">What happens to it.</param>
    /// <returns>The text.</returns>
    public static string Message(IReadOnlyList<UnsavedItem> items, string action = "Going to another branch leaves them behind.")
    {
        ArgumentNullException.ThrowIfNull(items);
        string[] names = [.. items.Select(i => i.Path.Split('/')[^1])];
        string shown = names.Length > 6 ? $"{string.Join(", ", names.Take(6))} and {names.Length - 6} more" : string.Join(", ", names);
        return $"{(items.Count == 1 ? "1 file has" : $"{items.Count} files have")} changes that are not saved: {shown}. {action}";
    }
}

/// <summary>What happens to an open file after the files of the project were replaced (another branch, a promote, a restored backup).</summary>
public enum ReloadStep
{
    /// <summary>It shows what is in the file.</summary>
    Keep,

    /// <summary>It shows what is in the file, and only has to know that.</summary>
    MarkSaved,

    /// <summary>The text of the file is loaded, as one change that Undo takes back.</summary>
    Load,

    /// <summary>The file is not there any more: its tab closes.</summary>
    Close,
}

/// <summary>The rule for the open files after the files of the project were replaced.</summary>
public static class ReloadRules
{
    /// <summary>Decides for one open file.</summary>
    /// <param name="disk">The text in the file now, or null when it is gone.</param>
    /// <param name="text">The text in the editor.</param>
    /// <param name="dirty">Whether the editor counts it as changed.</param>
    /// <returns>What to do.</returns>
    public static ReloadStep Decide(string? disk, string text, bool dirty)
    {
        if (disk is null) return ReloadStep.Close;
        if (!string.Equals(disk, text, StringComparison.Ordinal)) return ReloadStep.Load;
        return dirty ? ReloadStep.MarkSaved : ReloadStep.Keep;
    }
}
