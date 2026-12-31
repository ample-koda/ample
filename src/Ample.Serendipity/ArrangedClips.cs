using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The clips of a block on whole bars that the person moves, shortens or takes away, in the Playlist, the arrangement, the tracks and the lanes under the piano roll. A clip that is
/// moved takes its notes along, and one whose edge is dragged hides or shows bars (<see cref="ClipBarsWish.Moved"/>). <see cref="ClipRepeats.Arrange"/> writes the notes on the bars
/// where the clips need them; its summary says what could not stay as it was. Where the notes stay as they are, only the numbers in the header change.
/// </summary>
internal static class ArrangedClips
{
    /// <summary>Gives clips of a block another place or length, all in one change.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="changed">The clips that change and what they become.</param>
    /// <param name="seen">The clips that the numbers belong to, when an edit of another block in the same step can have changed them; else null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult With(string text, SongEditContext context, string block, IReadOnlyList<ClipBarsWish> changed, IReadOnlyList<Part>? seen = null)
    {
        if (There(text, context, block, seen, out bool other) is { } was && (was.Count > 1 || other) && changed.All(w => w.Clip >= 0 && w.Clip < was.Count))
        {
            List<ClipBarsWish> all = [.. was.Select((p, i) => changed.FirstOrDefault(w => w.Clip == i) ?? new ClipBarsWish(i, p.At, p.Length))];
            if (other || all.Min(w => w.At) != was.Min(p => p.At) || all.Any(w => w.Moved && w.At != was[w.Clip].At))
            {
                return InOrder(ClipRepeats.Arrange(text, context, block, all, seen), context, block, all);
            }
        }

        SongEditResult last = SongEditResult.Of(text);
        foreach (ClipBarsWish wish in changed)
        {
            (string? next, string? error) = TimelineEdits.WithPart(context.Parse(last.Text!), last.Text!, block, wish.Clip, wish.At, wish.Length);
            if (next is null) return SongEditResult.Refuse(error ?? "The clip could not be changed.");
            last = SongEditResult.Of(next);
        }

        return last;
    }

    /// <summary>Takes clips of a block away, all in one change.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="gone">The clips that go.</param>
    /// <param name="seen">The clips that the numbers belong to, when an edit of another block in the same step can have changed them; else null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Without(string text, SongEditContext context, string block, IReadOnlyCollection<int> gone, IReadOnlyList<Part>? seen = null)
    {
        if (There(text, context, block, seen, out bool other) is { } was && gone.All(i => i >= 0 && i < was.Count))
        {
            List<ClipBarsWish> stay = [.. was.Select((p, i) => new ClipBarsWish(i, p.At, p.Length)).Where(w => !gone.Contains(w.Clip))];
            if (stay.Count > 0 && (other || stay.Min(w => w.At) != was.Min(p => p.At))) return InOrder(ClipRepeats.Arrange(text, context, block, stay, seen), context, block, stay);
        }

        SongEditResult last = SongEditResult.Of(text);
        foreach (int part in gone.Distinct().OrderDescending())
        {
            (string? next, string? error) = TimelineEdits.WithoutPart(context.Parse(last.Text!), last.Text!, block, part);
            if (next is null) return SongEditResult.Refuse(error ?? "The clip could not be removed.");
            last = SongEditResult.Of(next);
        }

        return last;
    }

    // the clips that the numbers of an edit belong to, null when there is no such block; other: an edit before this one changed them
    private static IReadOnlyList<Part>? There(string text, SongEditContext context, string block, IReadOnlyList<Part>? seen, out bool other)
    {
        IReadOnlyList<Part>? now = context.Parse(text).Blocks.FirstOrDefault(b => b.Name == block)?.Parts;
        other = now is not null && seen is not null && !seen.Select(p => (p.At, p.Length)).SequenceEqual(now.Select(p => (p.At, p.Length)));
        return now is null ? null : seen ?? now;
    }

    // the clips keep their order in the header: the views know a clip by its number, and the chosen one would be another one after a move past its neighbour
    private static SongEditResult InOrder(SongEditResult made, SongEditContext context, string block, List<ClipBarsWish> order)
    {
        if (!made.Ok || context.Parse(made.Text!).Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return made;
        List<Part> left = [.. node.Parts], parts = [];
        foreach (ClipBarsWish wish in order)
        {
            // two clips can lie on the very same bars: each is taken once, or one would get the name of the other
            int at = left.FindIndex(p => p.At == wish.At && p.Length == wish.Length);
            if (at < 0) return made;
            parts.Add(left[at]);
            left.RemoveAt(at);
        }

        if (left.Count > 0 || parts.SequenceEqual(node.Parts)) return made;
        EditResult placed = Edits.SetParts(context.Parse(made.Text!), block, parts);
        return placed.Ok ? made with { Text = Edits.Apply(made.Text!, placed.Edits) } : made;
    }
}
