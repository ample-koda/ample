using System.Collections.Immutable;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>A question for Koda in the menu of a pattern.</summary>
/// <param name="Id">Its name in the corpus.</param>
/// <param name="Label">What the menu says; it is also what Koda is asked.</param>
/// <param name="Changes">Whether the answer is a change (a draft that the person accepts), and not only words.</param>
public sealed record TrackerKodaPhrase(string Id, string Label, bool Changes);

/// <summary>What Koda is asked from the tracker, and what it is told about the place. The twin of <c>web/lib/tracker-host/koda.mjs</c>; the corpus is
/// <c>spec-tests/tracker-ui/koda.json</c>.</summary>
public static class TrackerKoda
{
    /// <summary>The longest piece of a pattern that goes along with a question; Koda can read the rest itself.</summary>
    public const int MostCharacters = 3500;

    /// <summary>The questions, in the order of the menu.</summary>
    public static ImmutableArray<TrackerKodaPhrase> Phrases { get; } =
    [
        new("effect", "Explain this effect", false),
        new("pattern", "What does this pattern do?", false),
        new("bass", "Write a bass for these rows", true),
    ];

    /// <summary>Where a question is about, in words.</summary>
    /// <param name="id">The question.</param>
    /// <param name="module">The module.</param>
    /// <param name="grid">The grid.</param>
    /// <returns>The place.</returns>
    public static string Place(string id, TrackerModule module, TrackerGridModel grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (id == "effect") return $"the effect in row {TrackerCells.Number(grid.Row)}, channel {TrackerCells.Number(grid.Channel)} of pattern {TrackerCells.Number(grid.Pattern)}";
        TrackerSelection s = Range(id, module, grid);
        return $"pattern {TrackerCells.Number(s.Pattern)}, rows {TrackerCells.Number(s.Row1)} to {TrackerCells.Number(s.Row2)}, "
            + $"channels {TrackerCells.Number(s.Channel1)} to {TrackerCells.Number(s.Channel2)}";
    }

    /// <summary>What stands at the place: the cell and the help of its effect, or the rows as they are copied, cut at a whole row.</summary>
    /// <param name="id">The question.</param>
    /// <param name="module">The module.</param>
    /// <param name="grid">The grid.</param>
    /// <returns>The text.</returns>
    public static string Cells(string id, TrackerModule module, TrackerGridModel grid)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(grid);
        if (id == "effect")
        {
            TrackerCell cell = grid.Cell(module);
            return string.Join(' ', TrackerCells.Words(cell, module.Profile.Format)) + "\n" + TrackerCells.EffectLine(cell, module.Profile.Format);
        }

        string[] lines = CellCodec.WriteBlock(module, Range(id, module, grid)).TrimEnd('\n').Split('\n');
        int most = 0, length = 0;
        while (most < lines.Length && length + lines[most].Length + 1 <= MostCharacters) length += lines[most++].Length + 1;
        string text = string.Join('\n', lines, 0, most);
        return most == lines.Length ? text : text + $"\n(and {TrackerCells.Number(lines.Length - most)} more rows with something in them: read them with ample_tracker)";
    }

    /// <summary>What Koda looks at.</summary>
    /// <param name="id">The question.</param>
    /// <param name="file">The file in the project: the tracker file, the module, or the song of the block.</param>
    /// <param name="block">The block, or null for a file.</param>
    /// <param name="module">The module.</param>
    /// <param name="grid">The grid.</param>
    /// <returns>The subject.</returns>
    public static KodaSubject Subject(string id, string file, string? block, TrackerModule module, TrackerGridModel grid) =>
        new(file, block ?? string.Empty, Cells(id, module, grid)) { Place = Place(id, module, grid) };

    // the selection, or the whole pattern; a bass is written for what all the channels play in those rows
    private static TrackerSelection Range(string id, TrackerModule module, TrackerGridModel grid)
    {
        TrackerPattern pattern = module.Patterns[grid.Pattern];
        TrackerSelection? s = grid.Selection is null ? null : grid.Range();
        TrackerSelection whole = new(grid.Pattern, s?.Row1 ?? 0, 1, TrackerColumn.Note, s?.Row2 ?? pattern.Rows - 1, pattern.Channels, TrackerColumn.Param);
        return s is null || id == "bass" ? whole : whole with { Channel1 = s.Channel1, Channel2 = s.Channel2 };
    }
}
