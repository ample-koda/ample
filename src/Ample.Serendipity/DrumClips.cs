using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The song line of a drums block as clips: every section is a clip, and the bars of rest are the empty places between them. A block plays one pattern at a time, so a clip that is put
/// on other clips of the block takes their bars. The line it writes has all bars of the block, or the part of it that repeats.
/// </summary>
internal static class DrumClips
{
    /// <summary>The sections of a block over all its bars: the song line repeated, or cut, to the length of the block.</summary>
    /// <param name="node">The block.</param>
    /// <param name="bars">The bars it plays.</param>
    /// <returns>The sections, or null when the block has no song line that can be shown as clips.</returns>
    public static IReadOnlyList<PatternSection>? Of(BlockNode node, int bars)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Type == "drums" && node.Parts.Count <= 1 && Written(node) is { Count: > 0 } sections ? Fill(sections, bars) : null;
    }

    /// <summary>Whether the bars without a hit are written with the word rest in this block: a pattern of its own can have that name.</summary>
    /// <param name="node">The block.</param>
    /// <returns>True when rest is no pattern.</returns>
    public static bool Rests(BlockNode node) => DrumPatternSet.ParsePatterns(Word(node, "patterns")).Patterns.All(p => p.Name != DrumPatternSet.Rest);

    /// <summary>Repeats or cuts sections to a number of bars.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="bars">The bars.</param>
    /// <returns>The sections of exactly those bars.</returns>
    public static IReadOnlyList<PatternSection> Fill(IReadOnlyList<PatternSection> sections, int bars)
    {
        ArgumentNullException.ThrowIfNull(sections);
        List<PatternSection> all = [];
        for (int i = 0, left = sections.Count == 0 ? 0 : bars; left > 0; i = (i + 1) % sections.Count)
        {
            all.Add(sections[i] with { Bars = Math.Min(left, sections[i].Bars) });
            left -= sections[i].Bars;
        }

        return all;
    }

    /// <summary>A pattern on some bars; what lies there goes, and bars before it that had nothing become rest.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="name">The pattern.</param>
    /// <param name="at">Its first bar, from 1 at the start of the block.</param>
    /// <param name="bars">Its bars.</param>
    /// <returns>The sections.</returns>
    public static IReadOnlyList<PatternSection> Paint(IReadOnlyList<PatternSection> sections, string name, int at, int bars)
    {
        ArgumentNullException.ThrowIfNull(sections);
        int end = at + bars, total = sections.Sum(s => s.Bars) + 1;
        List<PatternSection> made = [.. Cut(sections, 1, Math.Min(at, total))];
        if (at > total) made.Add(new PatternSection(DrumPatternSet.Rest, at - total));
        for (int left = bars; left > 0; left -= 999) made.Add(new PatternSection(name, Math.Min(left, 999)));
        made.AddRange(Cut(sections, end, total));
        return JoinRests(made);
    }

    /// <summary>Takes the bars of a section away: they are rest.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="index">The section.</param>
    /// <returns>The sections.</returns>
    public static IReadOnlyList<PatternSection> Clear(IReadOnlyList<PatternSection> sections, int index)
    {
        ArgumentNullException.ThrowIfNull(sections);
        return JoinRests([.. sections.Select((s, i) => i == index ? s with { Name = DrumPatternSet.Rest } : s)]);
    }

    /// <summary>The shortest line that plays the same sections over those bars.</summary>
    /// <param name="sections">The sections of all bars.</param>
    /// <returns>The sections to write.</returns>
    public static IReadOnlyList<PatternSection> Short(IReadOnlyList<PatternSection> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        int bars = sections.Sum(s => s.Bars);
        for (int count = 1; count <= sections.Count / 2; count++)
        {
            PatternSection[] first = [.. sections.Take(count)];
            if (Fill(first, bars).SequenceEqual(sections)) return first;
        }

        return sections;
    }

    /// <summary>Writes other sections for a drums block, and makes the block longer when they end after it.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="bars">The bars it plays now.</param>
    /// <param name="change">Gives the new sections from those of now.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Edit(
        string text, SongEditContext context, string block, int bars, Func<IReadOnlyList<PatternSection>, IReadOnlyList<PatternSection>> change)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(change);
        AmpleDocument doc = context.Parse(text);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "drums", Parts.Count: <= 1 } node) return SongEditResult.Refuse($"{block} changed: try again.");
        // a block without a song line plays its pattern on every bar
        IReadOnlyList<PatternSection> now = Of(node, bars) ?? [.. Paint([], DrumPatternSet.Main, 1, bars)], next = change(now);
        if (now.SequenceEqual(next)) return SongEditResult.Of(text);
        if (next.Any(s => s.Name == DrumPatternSet.Rest) && !Rests(node))
        {
            return SongEditResult.Refuse($"{block} has a pattern called rest, so an empty place cannot be written. Give that pattern another name.");
        }

        int end = next.Sum(s => s.Bars);
        if (end > 10_000) return SongEditResult.Refuse("The clip ends too late.");
        (string? made, string? error) = Edits.WithParameters(doc, text, block, [("song", DrumPatternSet.FormatSong(Short(next)))], context.Parse, context.Spec);
        if (made is { } longer && end > bars && node.Parts is [var part]) (made, error) = TimelineEdits.WithPart(context.Parse(longer), longer, block, 0, part.At, end);
        return made is null ? SongEditResult.Refuse(error ?? "The song line could not be written.") : SongEditResult.Of(made);
    }

    /// <summary>The first bar of a section, from 1 at the start of the block.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="index">The section.</param>
    /// <returns>The bar.</returns>
    public static int StartOf(IReadOnlyList<PatternSection> sections, int index) => 1 + sections.Take(index).Sum(s => s.Bars);

    private static IReadOnlyList<PatternSection> Written(BlockNode node)
    {
        (IReadOnlyList<PatternSection> sections, IReadOnlyList<string> problems) = DrumPatternSet.ParseSong(Word(node, "song"));
        return problems.Count == 0 ? sections : [];   // a line that cannot be read is never written over from here
    }

    // the sections between two bars
    private static IEnumerable<PatternSection> Cut(IReadOnlyList<PatternSection> sections, int from, int to)
    {
        foreach ((_, PatternSection section, int start) in DrumPatternSet.Ranges(sections))
        {
            int first = Math.Max(from, start), end = Math.Min(to, start + section.Bars);
            if (end > first) yield return section with { Bars = end - first };
        }
    }

    private static List<PatternSection> JoinRests(List<PatternSection> sections)
    {
        List<PatternSection> made = [];
        foreach (PatternSection s in sections)
        {
            if (s.Name == DrumPatternSet.Rest && made.Count > 0 && made[^1].Name == s.Name && made[^1].Bars + s.Bars <= 999) made[^1] = s with { Bars = made[^1].Bars + s.Bars };
            else made.Add(s);
        }

        return made;
    }

    private static string? Word(BlockNode node, string name) =>
        node.Parameters.LastOrDefault(p => p.Name == name) is { } p ? Comments.WithoutTrailing(p.Value).Trim().Trim('"') : null;
}
