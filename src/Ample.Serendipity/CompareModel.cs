using Ample.Storage.History;

namespace Ample.Serendipity;

/// <summary>One file of a comparison of two states of the project.</summary>
/// <param name="Path">The project path.</param>
/// <param name="Change">What happened to it (added, changed, removed), as the history says it.</param>
/// <param name="Before">Its text in the first state, or empty.</param>
/// <param name="After">Its text in the second state, or empty.</param>
/// <param name="Binary">Whether it is no text (it holds a zero byte), so no lines are compared.</param>
/// <param name="Added">How many lines only the second state has.</param>
/// <param name="Removed">How many lines only the first state has.</param>
public sealed record ComparedFile(string Path, string Change, string Before, string After, bool Binary, int Added, int Removed)
{
    /// <summary>Gets the counts as the list shows them: "+2 -1", or "binary file".</summary>
    public string Counts => Binary ? "binary file" : FormattableString.Invariant($"+{Added} -{Removed}");

    /// <summary>Gets whether the texts differ only in how their lines end, which a view of the lines cannot show.</summary>
    public bool OnlyLineEnds => !Binary && Before != After && Bare(Before) == Bare(After);

    private static string Bare(string text)
    {
        string plain = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return plain.EndsWith('\n') ? plain[..^1] : plain;
    }
}

/// <summary>
/// The files that differ between two states, with the added and removed lines of each. The counts are those of the web's Compare (<c>web/app/diff.js</c>: a
/// last line without a line end is another line than one with it); the vectors in <c>spec-tests/history-model/diff-counts.json</c> hold both to it.
/// </summary>
public static class CompareModel
{
    private const long MaxCells = 4_000_000;   // the web's limit: past it the middle counts as all removed and all added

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
                (int added, int removed) = binary ? (0, 0) : Count(a, b);
                return new ComparedFile(c.Path, c.Change, a, b, binary, added, removed);
            }),
        ];
    }

    /// <summary>Counts the lines that only one of two texts has.</summary>
    /// <param name="before">The first text.</param>
    /// <param name="after">The second text.</param>
    /// <returns>The added and the removed lines.</returns>
    public static (int Added, int Removed) Count(string before, string after)
    {
        List<DiffLine> diff = LineDiff.Compute(Lines(before), Lines(after), MaxCells);
        return (diff.Count(d => d.Kind == DiffKind.New), diff.Count(d => d.Kind == DiffKind.Old));
    }

    // a last line without a line end is marked with a zero (a text never holds one), so it differs from the same line with an end
    private static string[] Lines(string text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        string[] parts = text.Split('\n');
        if (text.EndsWith('\n')) return parts[..^1];
        parts[^1] += '\0';
        return parts;
    }
}
