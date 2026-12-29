using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What a row of the list of patterns is.</summary>
internal enum PatternKind
{
    /// <summary>The notes or the sound of a block.</summary>
    Block,

    /// <summary>A pattern of a drums block with a name.</summary>
    Drums,

    /// <summary>A pattern of a sequencer.</summary>
    Sequence,
}

/// <summary>A row of the list of patterns.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Block">The block that is placed (the sequencer, for one of its patterns).</param>
/// <param name="Source">The block that is heard.</param>
/// <param name="Pattern">The name of the pattern inside the block, or null.</param>
/// <param name="Name">The name that is shown.</param>
/// <param name="Bars">Its length in bars.</param>
/// <param name="Clips">How many clips play it.</param>
internal sealed record PatternItem(PatternKind Kind, string Block, string Source, string? Pattern, string Name, int Bars, int Clips)
{
    /// <summary>Gets the colour of the pattern itself (<c>#rrggbb</c>), or null when it has that of its block.</summary>
    public string? Colour { get; init; }

    /// <summary>Gets the clip that holds its notes, or null.</summary>
    public string? Notes { get; init; }

    /// <summary>Gets a value indicating whether the block plays the whole song because it has no place.</summary>
    public bool Whole { get; init; }

    /// <summary>Gets the bars of the drums block, or 0 when its patterns cannot be put on bars (it is placed more than once).</summary>
    public int Room { get; init; }

    /// <summary>Gets the first bar of the drums block.</summary>
    public int Origin { get; init; } = 1;

    /// <summary>Gets a value indicating whether the patterns of the drums block are clips of their own.</summary>
    public bool Split { get; init; }

    /// <summary>Gets the text a line of the list has for a screen reader.</summary>
    public string Said => $"{Name}, {(Pattern is null ? string.Empty : Source + ", ")}{Bars} bar{(Bars == 1 ? string.Empty : "s")}, {Clips} clip{(Clips == 1 ? string.Empty : "s")}";
}

/// <summary>The patterns of a song for the list beside the Playlist: a row for every sound, for every named pattern of a drums block and for every pattern of a sequencer.</summary>
internal static class PatternList
{
    /// <summary>The rows, in the order of the lines of the song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="layout">Its lines.</param>
    /// <param name="clips">Its clips (<see cref="TrackModel"/>).</param>
    /// <param name="sequenceOf">Gives the text of the sequence of a sequencer, or null.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<PatternItem> Of(AmpleDocument doc, PlaylistLayout layout, IReadOnlyList<TrackClip> clips, Func<BlockNode, string?> sequenceOf)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(clips);
        ArgumentNullException.ThrowIfNull(sequenceOf);
        Dictionary<string, string> types = doc.Blocks.GroupBy(b => b.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Type, StringComparer.Ordinal);
        Dictionary<string, string> notes = new(StringComparer.Ordinal);
        foreach (PlaylistNoteSide side in layout.Lines.SelectMany(l => l.NoteSides))
        {
            if (side.Steps.FirstOrDefault(s => types.GetValueOrDefault(s) == "midi-clip") is { } clip) notes.TryAdd(side.Instrument, clip);
        }

        List<PatternItem> items = [];
        foreach (IGrouping<string, TrackClip> source in clips.GroupBy(c => c.Source, StringComparer.Ordinal))
        {
            BlockNode? node = doc.Blocks.FirstOrDefault(b => b.Name == source.Key);
            if (node?.Type == "sequencer" && Patterns(node, sequenceOf) is { Count: > 0 } patterns)
            {
                items.AddRange(patterns.Select(p => new PatternItem(PatternKind.Sequence, node.Name, node.Name, p.Name, p.Name, p.Bars, source.Count(c => c.Pattern == p.Name))
                {
                    Colour = p.Color.Length > 0 ? p.Color : null,
                }));
                continue;
            }

            TrackClip first = source.First();
            bool split = first.Drum is not null;   // its patterns are clips: this row is the pattern line of the block
            int length = split ? LengthOf(doc, node!, DrumPatternSet.Main) : Math.Max(1, (int)Math.Ceiling(first.Span - 1e-9));
            items.Add(new PatternItem(PatternKind.Block, first.Block, source.Key, null, source.Key, length, source.Count(c => !split || c.Drum == DrumPatternSet.Main))
            {
                Room = split || node?.Type == "drums" && source.Count() == 1 && !first.Fine ? (split ? first.Room : (int)Math.Round(first.Span)) : 0,
                Origin = split ? first.Origin : Math.Max(1, (int)Math.Floor(first.At)),
                Split = split,
                Notes = notes.GetValueOrDefault(source.Key),
                Whole = first.Whole,
            });
            if (node?.Type != "drums") continue;
            (IReadOnlyList<NamedPattern> named, _) = DrumPatternSet.ParsePatterns(Text(node, "patterns"));
            PatternItem own = items[^1];
            items.AddRange(named.Select(p => new PatternItem(PatternKind.Drums, node.Name, node.Name, p.Name, p.Name, LengthOf(doc, node, p.Name), source.Count(c => c.Drum == p.Name))
            {
                Room = own.Room,
                Origin = own.Origin,
                Split = own.Split,
            }));
        }

        return items;
    }

    private static int LengthOf(AmpleDocument doc, BlockNode node, string pattern) => NoteArt.OfDrums(node, doc.Project, pattern)?.Bars ?? 1;

    private static string? Text(BlockNode node, string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');

    private static IReadOnlyList<SeqPattern>? Patterns(BlockNode node, Func<BlockNode, string?> sequenceOf)
    {
        try
        {
            return sequenceOf(node) is { } text ? SequenceFile.Parse(text).Patterns : null;
        }
        catch (AmpleException)
        {
            return null;
        }
    }
}
