using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What a detail row of an open chain shows.</summary>
public enum PlaylistDetailKind
{
    /// <summary>The curve of a parameter that carries auto(…).</summary>
    Curve,

    /// <summary>The sections of a drums block's song.</summary>
    Drums,

    /// <summary>One channel of a sequencer's file.</summary>
    Channel,

    /// <summary>The patterns of a tracker, where they play.</summary>
    Patterns,

    /// <summary>The notes of one channel of a tracker.</summary>
    Notes,
}

/// <summary>A stretch of a detail row: a drum section or a sequencer clip, in song bars.</summary>
/// <param name="Index">The section it comes from (-1 for a sequencer clip).</param>
/// <param name="Name">The pattern.</param>
/// <param name="At">First bar (1-based).</param>
/// <param name="Bars">Length.</param>
public sealed record PlaylistPiece(int Index, string Name, int At, int Bars);

/// <summary>A detail row (L1.2, L1.3): a curve edited in place, a drum song edited in place, or a channel of a sequencer.</summary>
/// <param name="Kind">What it shows.</param>
/// <param name="Block">The block.</param>
/// <param name="Label">The text of the header.</param>
public sealed record PlaylistDetail(PlaylistDetailKind Kind, string Block, string Label)
{
    /// <summary>Gets the parameter that is written ("song" for drums, the automated one for a curve).</summary>
    public string Parameter { get; init; } = string.Empty;

    /// <summary>Gets the points of a curve.</summary>
    public IReadOnlyList<AutoPoint> Points { get; init; } = [];

    /// <summary>Gets the range of a curve.</summary>
    public AutoRange? Range { get; init; }

    /// <summary>Gets the sections of a drum song.</summary>
    public IReadOnlyList<PatternSection> Sections { get; init; } = [];

    /// <summary>Gets the patterns a section can play.</summary>
    public IReadOnlyList<string> Patterns { get; init; } = [];

    /// <summary>Gets the patterns of a tracker on the bars of the song. They are looked at here and changed in the tracker.</summary>
    public IReadOnlyList<Ample.Engine.Tracker.TrackerSpan> Spans { get; init; } = [];

    /// <summary>Gets the notes of a channel of a tracker.</summary>
    public IReadOnlyList<Ample.Engine.Tracker.TrackerSpanNote> Notes { get; init; } = [];

    /// <summary>Gets the bar of the song the block starts at.</summary>
    public int Start { get; init; } = 1;

    /// <summary>Gets how much later than the bars of <see cref="Start"/> a curve is heard, in bars: the block is a clip that lies inside its bar (<see cref="CurveBars.Late"/>).</summary>
    public double Late { get; init; }

    /// <summary>Gets the bars of every clip of a drum song that begins again in each (<see cref="ClipPlaces"/>): its first bar and its bars; null when the song goes on.</summary>
    public IReadOnlyList<ClipPlace>? Again { get; init; }

    /// <summary>Gets the clips of a channel (each piece's index is its place among the clips of the sequence).</summary>
    public IReadOnlyList<PlaylistPiece> Clips { get; init; } = [];

    /// <summary>Gets whether a channel's sequence is kept in the song (its clips can be edited here; a file is edited in the sequencer).</summary>
    public bool Embedded { get; init; }

    /// <summary>Gets the track a new clip of a channel goes on.</summary>
    public int Track { get; init; } = 1;

    /// <summary>Gets the length in bars of each pattern that plays a channel.</summary>
    public IReadOnlyDictionary<string, int> PatternBars { get; init; } = new Dictionary<string, int>();
}

/// <summary>The detail rows of a block and the pieces they draw (no window).</summary>
public static class PlaylistDetailRows
{
    private const int MostBars = 4096;
    private const int MostChannels = 64;

    /// <summary>Gives the detail rows of a block.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="sequenceText">Reads the file a sequencer names (resolved inside the project by the caller), or null.</param>
    /// <param name="tracker">Gives what a tracker block plays, or null while that is worked out.</param>
    /// <param name="spec">The language data when the song carries none: it says which parameters follow a curve. Without it only the first ones get a row.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<PlaylistDetail> For(
        AmpleDocument doc, string block, Func<string, string?>? sequenceText, Func<string, Ample.Engine.Tracker.TrackerArrangement?>? tracker = null, SpecData? spec = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } written) return [];
        BlockNode node = CurveCalls.Seen(written, doc);   // from ample 4 a spaced curve is a curve
        Dictionary<string, string> values = node.Parameters.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);
        int start = node.Parts.Count > 0 ? Math.Max(1, node.Parts.Min(p => p.At)) : 1;
        // the bars of a curve count from the start of the block, or of what feeds it; behind a mixer they are those of the song
        int curves = Ample.Engine.Engine.BuildEngine.TakeStartBar(doc, node);
        List<PlaylistDetail> rows = [];
        if (node.Type == "drums" && values.TryGetValue("song", out string? song))
        {
            (IReadOnlyList<PatternSection> sections, IReadOnlyList<string> problems) = DrumPatternSet.ParseSong(song);
            (IReadOnlyList<NamedPattern> patterns, _) = DrumPatternSet.ParsePatterns(values.GetValueOrDefault("patterns"));
            if (sections.Count > 0 && problems.Count == 0)
            {
                // a song the editor cannot read is never rewritten from here
                rows.Add(new(PlaylistDetailKind.Drums, block, block + " patterns")
                {
                    Parameter = "song",
                    Sections = sections,
                    Patterns = DrumPatternSet.SectionNames(patterns),
                    Start = start,
                    Again = ClipPlaces.Of(node),
                });
            }
        }

        // the options inside the sections stand under their path (filter1.cutoff)
        IEnumerable<(string Name, string Value)> inSections = node.Sections.SelectMany(s => s.Parameters.GroupBy(p => p.Name).Select(g => (s.Path + "." + g.Key, g.Last().Value)));
        foreach ((string name, string value) in values.Select(v => (v.Key, v.Value)).Concat(inSections))
        {
            if (!AutomationModel.IsAutomation(value) || AutomationModel.RangeOf(node.Type, name, values, (doc.Spec ?? spec) is { } shapes
                ? BlockTemplates.Of(doc, node, shapes) : null) is not { } range) continue;
            if (AutomationModel.Parse(value, range.Decimals) is not { } points) continue;
            rows.Add(new(PlaylistDetailKind.Curve, block, block + " " + name) { Parameter = name, Points = points, Range = range, Start = curves, Late = CurveBars.Late(doc, node) });
        }

        if (node.Type == "sequencer")
        {
            // a sequence kept in the song is used before a file, as the build does
            string? text = values.GetValueOrDefault("sequence") is { } kept && !string.IsNullOrWhiteSpace(kept) ? kept
                : PlaylistEditors.FileOf(node) is { Length: > 0 } file ? sequenceText?.Invoke(file) : null;
            bool embedded = values.GetValueOrDefault("sequence") is { } inSong && !string.IsNullOrWhiteSpace(inSong);
            if (text is not null) rows.AddRange(Channels(block, text, start, embedded));
        }

        if (node.Type == "tracker" && tracker?.Invoke(block) is { } played)
        {
            rows.Add(new(PlaylistDetailKind.Patterns, block, block + " patterns") { Start = start, Spans = played.Spans });
            rows.AddRange(played.Channels.Take(MostChannels).Select(c => new PlaylistDetail(PlaylistDetailKind.Notes, block, block + " · " + c.Name) { Start = start, Notes = c.Notes }));
        }

        return rows;
    }

    /// <summary>Gives one row per channel of a sequence file, with the clips of the patterns that play it.</summary>
    /// <param name="block">The block.</param>
    /// <param name="text">The file.</param>
    /// <param name="start">The bar the block starts at.</param>
    /// <returns>The rows (none when the file cannot be read).</returns>
    /// <param name="embedded">Whether the sequence is kept in the song.</param>
    public static IReadOnlyList<PlaylistDetail> Channels(string block, string text, int start, bool embedded = false)
    {
        SequenceFile seq;
        try
        {
            seq = SequenceFile.Parse(text);
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException or Ample.Core.Abstractions.AmpleException)
        {
            return [];
        }

        var patterns = seq.Patterns.GroupBy(p => p.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => seq.RowsOf(g.First()), StringComparer.Ordinal);
        return
        [
            .. seq.Channels.Take(MostChannels).Select(channel => new PlaylistDetail(PlaylistDetailKind.Channel, block, block + " · " + channel.Name)
            {
                Start = start,
                Embedded = embedded,
                Track = seq.Clips.FirstOrDefault(c => patterns.TryGetValue(c.Pattern, out var played) && played.ContainsKey(channel.Name))?.Track ?? 1,
                Patterns = [.. patterns.Where(p => p.Value.ContainsKey(channel.Name)).Select(p => p.Key)],
                PatternBars = seq.Patterns.Where(p => patterns.TryGetValue(p.Name, out var played) && played.ContainsKey(channel.Name))
                    .GroupBy(p => p.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => Math.Max(1, g.First().Bars), StringComparer.Ordinal),
                Clips =
                [
                    .. seq.Clips.Select((c, i) => (c, i)).Where(x => patterns.TryGetValue(x.c.Pattern, out var played) && played.ContainsKey(channel.Name))
                        .Select(x => new PlaylistPiece(x.i, x.c.Pattern, start + x.c.At - 1, x.c.Bars)),
                ],
            }),
        ];
    }

    /// <summary>Gives the sections of a drum song as they repeat from the block's start up to a bar.</summary>
    /// <param name="sections">The sections of one round.</param>
    /// <param name="start">The bar the block starts at.</param>
    /// <param name="end">The last bar that is shown.</param>
    /// <returns>The pieces.</returns>
    public static IReadOnlyList<PlaylistPiece> Pieces(IReadOnlyList<PatternSection> sections, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(sections);
        List<PlaylistPiece> pieces = [];
        if (sections.Sum(s => (long)s.Bars) <= 0) return pieces;
        int last = Math.Min(end, MostBars);
        for (int at = start; at <= last;)
        {
            for (int i = 0; i < sections.Count && at <= last; i++)
            {
                pieces.Add(new(i, sections[i].Name, at, sections[i].Bars));
                at += Math.Max(1, sections[i].Bars);
            }
        }

        return pieces;
    }

    /// <summary>Gives the place a dragged section lands on: before the first section whose middle lies right of the pointer.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="from">The dragged one.</param>
    /// <param name="bars">The pointer, in bars from the start of its round.</param>
    /// <returns>The new place.</returns>
    public static int DropIndex(IReadOnlyList<PatternSection> sections, int from, double bars)
    {
        ArgumentNullException.ThrowIfNull(sections);
        double at = 0;
        int place = 0;
        for (int i = 0; i < sections.Count; i++)
        {
            if (i != from && bars > at + (sections[i].Bars / 2.0)) place++;
            at += sections[i].Bars;
        }

        return place;
    }
}
