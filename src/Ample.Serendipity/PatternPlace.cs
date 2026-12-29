using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What is heard now, for the views that show a pattern.</summary>
/// <param name="Bar">The bar of the song from 1 with its fraction; for a pattern alone the bars since its start, from 0.</param>
/// <param name="Block">The block that plays alone, or null when the song plays.</param>
/// <param name="Pattern">The pattern of that block that goes round alone, or null when the block plays what it has in the song.</param>
public readonly record struct HeardPlace(double Bar, string? Block, string? Pattern);

/// <summary>Where a pattern is while the song or its block plays: the engine's own rule for the bars (Renderers and SamplerRenderers, the drums).</summary>
public static class PatternPlace
{
    /// <summary>The place in a pattern at a bar of the song.</summary>
    /// <param name="node">The block.</param>
    /// <param name="seq">The sequence of a sequencer, else null.</param>
    /// <param name="pattern">The pattern (<see cref="DrumPatternSet.Main"/> for the pattern line of a drums block).</param>
    /// <param name="bars">The bars of the pattern.</param>
    /// <param name="bar">The bar of the song, from 1 with its fraction.</param>
    /// <returns>The bars since the start of the pattern, from 0, or null when it does not play there.</returns>
    public static double? In(BlockNode node, SequenceFile? seq, string pattern, int bars, double bar)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (bar < 1 || bars < 1 || !double.IsFinite(bar)) return null;
        int whole = (int)Math.Floor(bar);
        double part = bar - whole;
        if (node.Parts.Count > 0 && !node.Parts.Any(p => whole >= p.At && whole < p.At + p.Length)) return null;
        int first = node.Parts.Count > 0 ? node.Parts.Min(p => p.At) : 1;
        IReadOnlyList<ClipPlace>? places = ClipPlaces.Of(node);
        whole -= first - 1;   // a block is made on bars of its own, from 1, and put at its first placement
        if (node.Type == "sequencer")
        {
            if (seq is null) return null;
            int own = ClipPlaces.SourceBar(places, whole);
            return SequenceReads.PlayingAt(seq, own + part) is { } now && now.Pattern == pattern ? now.PatternBar : null;
        }

        (IReadOnlyList<PatternSection> sections, _) = DrumPatternSet.ParseSong(node.Parameters.LastOrDefault(p => p.Name == "song")?.Value.Trim().Trim('"'));
        int Source(int at) => ClipPlaces.SourceBar(places, at) is > 0 and var source ? source : at;   // as the engine counts them
        if (DrumPatternSet.NameAtBar(sections, Source(whole) - 1) != pattern) return null;
        int played = 0;   // a pattern of more bars goes on where it was the last time it played
        for (int at = 1; bars > 1 && at < whole; at++)
        {
            if (places is not null && Source(at) == 1) played = 0;
            if (DrumPatternSet.NameAtBar(sections, Source(at) - 1) == pattern) played++;
        }

        if (places is not null && Source(whole) == 1) played = 0;
        return (played % bars) + part;
    }
}
