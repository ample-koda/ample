namespace Ample.Language;

/// <summary>
/// The patterns of a sequence. A variation starts with the rows of its base and keeps only what differs; it always comes after its base and never outlives it.
/// </summary>
public static partial class SequenceEdits
{
    private const string NoPattern = "There is no such pattern.";
    private const string BadLength = "A pattern has 1 to 999 bars.";

    private static IEnumerable<KeyValuePair<string, SongEditRule>> PatternRules =>
    [
        new("seq.pattern-add", (text, op, _) => AddPattern(text, op.TextOrNull("name"), op.WholeOrNull("bars") ?? 1)),
        new("seq.pattern-copy", (text, op, _) => DuplicatePattern(text, op.Text("pattern"))),
        new("seq.pattern-variation", (text, op, _) => AddVariation(text, op.Text("pattern"))),
        new("seq.pattern-flatten", (text, op, _) => FlattenVariations(text, op.Text("pattern"))),
        new("seq.pattern-rename", (text, op, _) => RenamePattern(text, op.Text("pattern"), op.Text("to"))),
        new("seq.pattern-remove", (text, op, _) => DeletePattern(text, op.Text("pattern"))),
        new("seq.pattern-set", (text, op, _) => SetPattern(text, op.Text("pattern"), op.WholeOrNull("bars"), op.TextOrNull("color"))),
        new("seq.pattern-move", (text, op, _) => MovePattern(text, op.Text("pattern"), op.Whole("to"))),
        new("seq.pattern-alone", (text, op, _) => IsolatePattern(text, op.Text("pattern"))),
    ];

    /// <summary>Adds an empty pattern with a name that is free.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="name">The wished name (null or blank: pattern).</param>
    /// <param name="bars">The bars (1 to 999).</param>
    /// <returns>The result; the new pattern is chosen.</returns>
    public static SongEditResult AddPattern(string text, string? name, int bars = 1) => Change(text, seq => !IsLength(bars)
        ? BadLength
        : Added(seq, new SeqPattern(FreePattern(seq, string.IsNullOrWhiteSpace(name) ? "pattern" : name), bars, string.Empty, NoRows())));

    /// <summary>Copies a pattern under a new name (its comments stay with the original).</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The result; the copy is chosen.</returns>
    public static SongEditResult DuplicatePattern(string text, string pattern) => Change(text, seq => Find(seq, pattern) is { } source
        ? Added(seq, source with { Name = FreePattern(seq, pattern + "-copy"), Notes = null, RowNotes = null })
        : NoPattern);

    /// <summary>A new variation of a pattern (of its base when the pattern is a variation itself): base-b, base-b-2 ..., with no rows of its own yet.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The result; the variation is chosen.</returns>
    public static SongEditResult AddVariation(string text, string pattern) => Change(text, seq =>
    {
        if (Find(seq, pattern) is not { } source) return NoPattern;
        SeqPattern plain = source.From.Length > 0 ? Find(seq, source.From)! : source;   // the reader refuses a variation without its base
        return Added(seq, new SeqPattern(FreePattern(seq, plain.Name + "-b"), plain.Bars, plain.Color, NoRows(), plain.Name));
    });

    /// <summary>The variations of a pattern made patterns of their own: each keeps the rows it plays now (its base's with its own on top) and no longer names the base.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The base pattern.</param>
    /// <returns>The result.</returns>
    public static SongEditResult FlattenVariations(string text, string pattern) => Change(text, seq => Find(seq, pattern) is null
        ? NoPattern
        : seq with { Patterns = [.. seq.Patterns.Select(p => p.From == pattern ? p with { Rows = seq.RowsOf(p), From = string.Empty } : p)] });

    /// <summary>Renames a pattern, the variations made from it and its clips.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The old name.</param>
    /// <param name="to">The new name.</param>
    /// <returns>The result; the pattern is chosen.</returns>
    public static SongEditResult RenamePattern(string text, string pattern, string to) => Change(text, seq =>
    {
        if (Find(seq, pattern) is null) return NoPattern;
        if (!IsName(to) || Find(seq, to) is not null) return BadName;
        return new(
            seq with
            {
                Patterns = [.. seq.Patterns.Select(p => p with { Name = p.Name == pattern ? to : p.Name, From = p.From == pattern ? to : p.From })],
                Clips = [.. seq.Clips.Select(c => c.Pattern == pattern ? c with { Pattern = to } : c)],
            },
            SongSelection.One("pattern", to));
    });

    /// <summary>Deletes a pattern with its variations and their clips.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The result; no pattern is chosen.</returns>
    public static SongEditResult DeletePattern(string text, string pattern) => Change(text, seq =>
    {
        if (Find(seq, pattern) is null) return NoPattern;
        IReadOnlySet<string> gone = PatternFamily(seq, pattern);
        return new(
            seq with { Patterns = [.. seq.Patterns.Where(p => !gone.Contains(p.Name))], Clips = [.. seq.Clips.Where(c => !gone.Contains(c.Pattern))] },
            SongSelection.None("pattern"));
    });

    /// <summary>Sets the length (1 to 999 bars) or the colour of a pattern; what is null stays, an empty colour goes.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="bars">The bars, or null.</param>
    /// <param name="color">The colour (#rrggbb), or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult SetPattern(string text, string pattern, int? bars = null, string? color = null) => Change(text, seq => Find(seq, pattern) is null ? NoPattern
        : bars is { } b && !IsLength(b) ? BadLength
        : !IsColor(color) ? BadColor
        : seq with { Patterns = [.. seq.Patterns.Select(p => p.Name != pattern ? p : p with { Bars = bars ?? p.Bars, Color = color ?? p.Color })] });

    /// <summary>Moves a pattern to another place in the row of patterns; a move that would put a variation before its base is refused.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="to">The place (0-based, kept inside the row).</param>
    /// <returns>The result.</returns>
    public static SongEditResult MovePattern(string text, string pattern, int to) => Change(text, seq =>
    {
        if (Find(seq, pattern) is not { } moved) return NoPattern;
        List<SeqPattern> order = [.. seq.Patterns];
        int from = order.IndexOf(moved), place = Math.Clamp(to, 0, order.Count - 1);
        if (from == place) return seq;
        order.RemoveAt(from);
        order.Insert(place, moved);
        bool broken = order.Where((p, i) => p.From.Length > 0 && order.FindIndex(b => b.Name == p.From) > i).Any();
        return broken ? "A variation stays after the pattern it is made from." : seq with { Patterns = order };
    });

    /// <summary>
    /// The sequence that plays one pattern alone, for an audition: its only clip is that pattern at bar 1 on track 1, without a loop range; the pattern needs no place on the playlist.
    /// The other patterns stay, because a variation reads its base.
    /// </summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The result.</returns>
    public static SongEditResult IsolatePattern(string text, string pattern) => Change(text, seq => Find(seq, pattern) is { } p
        ? seq with { Clips = [new SeqClip(p.Name, 1, 1, p.Bars)], Loop = null }
        : NoPattern);

    /// <summary>The names that go with a pattern: the pattern and the variations made from it.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The names.</returns>
    public static IReadOnlySet<string> PatternFamily(SequenceFile seq, string pattern)
    {
        ArgumentNullException.ThrowIfNull(seq);
        return seq.Patterns.Where(p => p.From == pattern).Select(p => p.Name).Prepend(pattern).ToHashSet(StringComparer.Ordinal);   // a variation has no variations: the reader refuses it
    }

    private static SeqPattern? Find(SequenceFile seq, string pattern) => seq.Patterns.FirstOrDefault(p => p.Name == pattern);

    private static string FreePattern(SequenceFile seq, string name) => UniqueName(name, seq.Patterns.Select(p => p.Name));

    private static Changed Added(SequenceFile seq, SeqPattern pattern) => pattern.Name.Length > MaxName
        ? LongName
        : new Changed(seq with { Patterns = [.. seq.Patterns, pattern] }, SongSelection.One("pattern", pattern.Name));

    private static bool IsLength(int bars) => bars is >= 1 and <= 999;

    private static OrderedDictionary<string, string> NoRows() => new(StringComparer.Ordinal);
}
