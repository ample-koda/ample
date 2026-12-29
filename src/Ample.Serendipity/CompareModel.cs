using Ample.Storage.History;

namespace Ample.Serendipity;

/// <summary>One file of a comparison of two states of the project.</summary>
/// <param name="Path">The project path.</param>
/// <param name="Change">What happened to it (added, changed, removed), as the history says it.</param>
/// <param name="Before">Its text in the first state, or empty.</param>
/// <param name="After">Its text in the second state, or empty.</param>
/// <param name="Binary">Whether it is no text (it holds a zero byte), so no lines are compared.</param>
/// <param name="Count">How many lines differ, the same count as the view of the lines gives.</param>
public sealed record ComparedFile(string Path, string Change, string Before, string After, bool Binary, DiffCount Count)
{
    /// <summary>Gets what happened to the file as the list shows it: "1 line changed, 2 added", "added, 3 lines", "line ends changed" or "changed, binary file".</summary>
    public string What
    {
        get
        {
            if (Binary) return Change + ", binary file";
            if (Change == "changed") return OnlyLineEnds ? "line ends changed" : Before == After ? Change : Count.Text;
            int lines = Count.Added + Count.Removed;
            return Change + (lines == 1 ? ", 1 line" : FormattableString.Invariant($", {lines} lines"));
        }
    }

    /// <summary>Gets whether the texts differ only in how their lines end, which a view of the lines cannot show.</summary>
    public bool OnlyLineEnds => !Binary && Before != After && !Count.Any;

    /// <summary>Gets whether both are texts: no zero byte and no character that could not be read.</summary>
    public bool IsText => !Binary && !Before.Contains('\uFFFD', StringComparison.Ordinal) && !After.Contains('\uFFFD', StringComparison.Ordinal);
}

/// <summary>
/// The files that differ between two states, with the count of each. The web's Compare (<c>web/app/diff.js</c>) counts added and removed lines: a changed line is one
/// of each there, and a last line without a line end is another line than one with it. The vectors in <c>spec-tests/history-model/diff-counts.json</c> hold both to one
/// comparison.
/// </summary>
public static class CompareModel
{
    /// <summary>The reference of the project as it is now: the open text of a file that is open, otherwise the file on the disk. The history has no reference like it.</summary>
    public const string Now = "now:";

    /// <summary>The reference of the state before the first checkpoint: no files.</summary>
    public const string Nothing = "nothing:";

    /// <summary>Whether a reference is no state of the history but one of the two above.</summary>
    /// <param name="reference">The reference.</param>
    /// <returns>True for <see cref="Now"/> and <see cref="Nothing"/>.</returns>
    public static bool IsOwn(string? reference) => reference is Now or Nothing;

    /// <summary>Lists what differs between the files of two states, with the words of the history.</summary>
    /// <param name="before">The files of the first state.</param>
    /// <param name="after">The files of the second state.</param>
    /// <returns>The files, by path.</returns>
    public static IReadOnlyList<FileChange> Differences(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        List<FileChange> found = [];
        foreach (string path in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            if (!before.TryGetValue(path, out string? a)) found.Add(new(path, "added"));
            else if (!after.TryGetValue(path, out string? b)) found.Add(new(path, "removed"));
            else if (a != b) found.Add(new(path, "changed"));
        }

        return found;
    }

    /// <summary>The files of the project as they are now: an open text goes before the file on the disk, unless only its line ends are others.</summary>
    /// <param name="disk">The files on the disk that the history keeps.</param>
    /// <param name="open">The open texts, by project path.</param>
    /// <param name="known">Whether the other state has a file: an open text that is on neither side is not part of the comparison.</param>
    /// <returns>The files.</returns>
    public static IReadOnlyDictionary<string, string> NowOf(
        IReadOnlyDictionary<string, string> disk, IReadOnlyDictionary<string, string> open, Func<string, bool> known)
    {
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(known);
        Dictionary<string, string> now = new(disk, StringComparer.Ordinal);
        foreach ((string path, string text) in open)
        {
            bool counts = disk.TryGetValue(path, out string? saved) ? saved != text && DiffTable.CountOf(saved, text).Any : known(path);
            if (counts) now[path] = text;
        }

        return now;
    }

    /// <summary>Works out the files of a comparison.</summary>
    /// <param name="changes">What differs, as the history says it.</param>
    /// <param name="before">The files of the first state.</param>
    /// <param name="after">The files of the second state.</param>
    /// <returns>The files, in the order of <paramref name="changes"/>.</returns>
    public static IReadOnlyList<ComparedFile> Files(
        IReadOnlyList<FileChange> changes, IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return
        [
            .. changes.Select(c =>
            {
                string a = before.GetValueOrDefault(c.Path) ?? string.Empty, b = after.GetValueOrDefault(c.Path) ?? string.Empty;
                bool binary = a.Contains('\0', StringComparison.Ordinal) || b.Contains('\0', StringComparison.Ordinal);
                return new ComparedFile(c.Path, c.Change, a, b, binary, binary ? default : DiffTable.CountOf(a, b));
            }),
        ];
    }
}
