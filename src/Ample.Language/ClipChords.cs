namespace Ample.Language;

/// <summary>
/// How a midi-clip reads its <c>chords</c> line: one rule for the build, the note pipelines, the checks and the migration.
/// Up to 0.3.1 a clip knew the qualities up to 9 (maj7, m7, 7, m7b5, 6, m6, sus2, sus4, add9, 9 ...); any other symbol fell back to a triad without a message,
/// and a symbol whose quality starts with m became minor: Cmaj9 played C Eb G, Gm11 played G Bb D, D7sus4 played D F# A. From ample 4 a clip builds every quality of
/// <see cref="NoteTheory.Qualities"/> in full. A clip of ample 3 or older keeps the old reading through the migration (<c>chord-symbols ample-legacy-v0.3.1</c>);
/// <c>chord-symbols full</c> takes the new one in any clip.
/// </summary>
public static class ClipChords
{
    /// <summary>The name of the line.</summary>
    public const string Parameter = "chord-symbols";

    /// <summary>The word of the full reading (the default from ample 4 on).</summary>
    public const string Full = "full";

    /// <summary>The word of the old reading (0.3.1 is the last release that had it).</summary>
    public const string Legacy = "ample-legacy-v0.3.1";

    /// <summary>The first version whose clips build every quality in full.</summary>
    public const int FullFrom = 4;

    /// <summary>The block type the line belongs to.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "midi-clip" };

    // the qualities a clip knew up to 0.3.1, exactly as NoteTheory had them then
    private static readonly HashSet<string> OldQualities = new(StringComparer.Ordinal)
    {
        "maj7", "m7b5", "dim7", "sus2", "sus4", "add9", "min", "maj", "dim", "aug", "m7", "m6", "7", "6", "9", "m", string.Empty,
    };

    /// <summary>Whether the <c>chord-symbols</c> line of a clip asks for the old reading.</summary>
    /// <param name="option">The text of the line, or null.</param>
    public static bool IsLegacy(string? option) => string.Equals((option ?? string.Empty).Trim().Trim('"').Trim(), Legacy, StringComparison.Ordinal);

    /// <summary>Whether a block is a clip whose <c>chord-symbols</c> line asks for the old reading.</summary>
    /// <param name="block">The block.</param>
    public static bool IsLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Types.Contains(block.Type) && IsLegacy(Said(block));
    }

    /// <summary>Whether a name is the line of this rule.</summary>
    /// <param name="name">The parameter name.</param>
    public static bool IsLine(string name) => name == Parameter;

    /// <summary>
    /// The tones of one chord symbol of a clip around C3, slash chords included (<see cref="NoteTheory.TryChordTones"/>). The full reading builds every quality;
    /// a symbol that is not a chord plays the triad of its root (minor when the rest starts with m and is not maj). The old reading knew fewer qualities and fell
    /// back to <see cref="ClipShorthand.Triad"/>, which reads maj9 as minor.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <param name="legacy">Read it as 0.3.1 did.</param>
    /// <returns>The MIDI notes.</returns>
    public static int[] Tones(string symbol, bool legacy)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        string main = MainOf(symbol);
        if (legacy && !OldQualities.Contains(QualityOf(main))) return ClipShorthand.Triad(main.Length > 0 ? main : "C");
        if (NoteTheory.TryChordTones(symbol, 48, out int[] tones, out _)) return tones;
        return legacy ? ClipShorthand.Triad(main.Length > 0 ? main : "C") : FullTriad(main);
    }

    /// <summary>Whether a symbol is a chord the full reading builds (its root and quality are known; a slash names a note or nothing).</summary>
    /// <param name="symbol">The symbol.</param>
    public static bool IsChord(string symbol) => NoteTheory.TryChordTones(symbol ?? string.Empty, 48, out _, out bool badBass) && !badBass;

    /// <summary>Whether the two readings give a symbol other tones.</summary>
    /// <param name="symbol">The symbol.</param>
    public static bool ReadsDifferently(string symbol) => !Tones(symbol, true).SequenceEqual(Tones(symbol, false));

    /// <summary>The symbols of a clip's chords that the two readings play differently, each once, in the order of the line; empty when the clip plays no chords.</summary>
    /// <param name="block">The clip.</param>
    public static IReadOnlyList<string> Differing(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type) || !PlaysChords(block)) return [];
        return [.. Symbols(Value(block, "chords")).Where(ReadsDifferently).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The symbols of a clip's chords that are not a chord in the full reading, each once.</summary>
    /// <param name="block">The clip.</param>
    public static IReadOnlyList<string> Unknown(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type)) return [];
        return [.. Symbols(Value(block, "chords")).Where(s => !IsChord(s)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The step from ample 3: a clip that plays chords that the two readings play differently, and says nothing, gets the word of the old reading; any other block
    /// is left as it is.
    /// </summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return !Types.Contains(block.Type) || Said(block).Length > 0 || Differing(block).Count == 0
            ? block
            : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);
    }

    /// <summary>The step from ample 3 with the song known: the same as <see cref="KeepLegacy(BlockNode)"/> (the reading does not depend on other blocks).</summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    public static BlockNode KeepLegacy(BlockNode block, SongFacts song) => KeepLegacy(block);

    /// <summary>What the step asks about one clip: the symbols that change, with the notes of both readings; empty when nothing changes.</summary>
    /// <param name="block">The clip.</param>
    /// <param name="song">The facts of the song.</param>
    public static string Question(BlockNode block, SongFacts song)
    {
        IReadOnlyList<string> differing = Differing(block);
        if (differing.Count == 0) return string.Empty;
        IEnumerable<string> each = differing.Take(4).Select(s => $"{s} plays {Names(Tones(s, false))}; ample 3 played {Names(Tones(s, true))}");
        return string.Join("; ", each) + (differing.Count > 4 ? $" (and {differing.Count - 4} more)" : string.Empty) + ".";
    }

    /// <summary>A cheap look at the lines of a song: whether one may hold a chords line.</summary>
    /// <param name="lines">The lines.</param>
    public static bool MayBeIn(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(l => l.Contains("chords", StringComparison.Ordinal));
    }

    /// <summary>
    /// The lines of a clip as the identity of its take has them: <c>chord-symbols full</c> for a clip whose chords the full reading plays differently, nothing for any
    /// other clip, so the takes of older songs and of clips with the chords both readings know are found again.
    /// </summary>
    /// <param name="block">The block, as it is built.</param>
    /// <param name="lines">Its lines.</param>
    public static IEnumerable<Parameter> Identity(BlockNode block, IEnumerable<Parameter> lines)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(lines);
        if (!Types.Contains(block.Type)) return lines;
        IEnumerable<Parameter> rest = lines.Where(p => !IsLine(p.Name));
        return !IsLegacy(block) && Differing(block).Count > 0 ? rest.Append(new Parameter(Parameter, Full, block.Line)) : rest;
    }

    private static string Said(BlockNode block) => (Value(block, Parameter) ?? string.Empty).Trim().Trim('"').Trim();

    private static string? Value(BlockNode block, string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value;

    // a clip plays its chords only when it has no notes and no melody (the renderer: notes win over a melody, a melody over chords)
    private static bool PlaysChords(BlockNode block) =>
        Value(block, "notes") is null && Value(block, "notes-file") is null && Value(block, "file") is null
        && (Value(block, "melody") ?? string.Empty).Trim().Trim('"').Length == 0;

    private static IEnumerable<string> Symbols(string? chords) =>
        ClipShorthand.ChordList(chords).SelectMany(bar => bar.Split('.', StringSplitOptions.RemoveEmptyEntries));

    private static string MainOf(string symbol)
    {
        int slash = symbol.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 ? symbol[..slash] : symbol;
    }

    private static string QualityOf(string main) => main.Length > 1 && main[1] is '#' or 'b' ? main[2..] : main.Length > 0 ? main[1..] : string.Empty;

    // the triad of the root of a symbol that is not a chord: minor when the rest starts with m and is not maj
    private static int[] FullTriad(string main)
    {
        string rootText = main.Length > 1 && main[1] is '#' or 'b' ? main[..2] : main.Length > 0 ? main[..1] : "C";
        int pc = NoteTheory.TryRoot(rootText, out int parsed) ? parsed : 0;
        string rest = main.Length >= rootText.Length ? main[rootText.Length..] : string.Empty;
        bool minor = rest.StartsWith('m') && !rest.StartsWith("maj", StringComparison.Ordinal);
        int root = 48 + pc;
        return [root, root + (minor ? 3 : 4), root + 7];
    }

    private static string Names(int[] tones) => string.Join(" ", tones.Select(NoteName));

    private static string NoteName(int midi)
    {
        string[] names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
        return names[((midi % 12) + 12) % 12];
    }
}
