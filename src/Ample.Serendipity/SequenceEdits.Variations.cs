using Ample.Audio.Engine;

namespace Ample.Serendipity;

/// <summary>
/// The variations of a pattern (plan/native-studio-gaps.md I1, the twin of <c>addVariation</c> and <c>flattenVariations</c> in <c>web/lib/seq-model.mjs</c>): a variation
/// starts with the rows of its base and keeps only what differs; flattening makes the variations of a pattern patterns of their own, each with the rows it plays now.
/// </summary>
public static partial class SequenceEdits
{
    /// <summary>A new variation of a pattern (of its base when the pattern is a variation itself): base-b, base-c…, with no own rows yet.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="from">The pattern.</param>
    /// <returns>The new sequence and the name of the variation (the pattern itself when it is not there).</returns>
    public static (SequenceFile Seq, string Name) AddVariation(SequenceFile seq, string from)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (seq.Patterns.FirstOrDefault(p => p.Name == from) is not { } source) return (seq, from);
        string baseName = source.From.Length > 0 ? source.From : source.Name;
        if (seq.Patterns.FirstOrDefault(p => p.Name == baseName) is not { } baseline) return (seq, from);
        string unique = UniqueName(baseName + "-b", seq.Patterns.Select(p => p.Name));
        SeqPattern variation = new(unique, baseline.Bars, baseline.Color, new Dictionary<string, string>(StringComparer.Ordinal), baseName);
        return (With(seq, patterns: [.. seq.Patterns, variation]), unique);
    }

    /// <summary>The variations of a pattern made patterns of their own: each keeps the rows it plays now (its base's with its own on top) and no longer names the base.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The base pattern.</param>
    public static SequenceFile FlattenVariations(SequenceFile seq, string name)
    {
        ArgumentNullException.ThrowIfNull(seq);
        return With(seq, patterns: [.. seq.Patterns.Select(p => p.From != name ? p : p with
        {
            Rows = new Dictionary<string, string>(seq.RowsOf(p), StringComparer.Ordinal),
            From = string.Empty,
        })]);
    }

    /// <summary>The names of the variations of a pattern.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The base pattern.</param>
    public static IReadOnlyList<string> VariationsOf(SequenceFile seq, string name)
    {
        ArgumentNullException.ThrowIfNull(seq);
        return [.. seq.Patterns.Where(p => p.From == name).Select(p => p.Name)];
    }
}
