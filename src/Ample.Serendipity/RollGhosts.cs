using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A note of another clip, drawn grey behind the notes of the roll.</summary>
/// <param name="Start">The start in beats from the start of the open clip.</param>
/// <param name="Length">The length in beats.</param>
/// <param name="Pitch">The pitch.</param>
/// <param name="Clip">The clip it belongs to.</param>
public readonly record struct GhostNote(double Start, double Length, int Pitch, string Clip);

/// <summary>
/// The notes of the other clips that sound in the bars of the open clip (issue 70; the web's <c>ghostList</c>). Each clip has its own time, from its first place in the song;
/// the notes are put on the time of the open clip here. Pure: the caller gives the notes a clip plays, so nothing is worked out on the window's thread.
/// </summary>
public static class RollGhosts
{
    /// <summary>The most clips that are looked at.</summary>
    public const int MaxClips = 64;

    /// <summary>The most notes that are drawn.</summary>
    public const int MaxNotes = 4000;

    /// <summary>The clips that sound in the bars of a clip. A clip without a place plays from bar 1.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="clip">The open clip.</param>
    /// <returns>The other clips, in the order of the song.</returns>
    public static IReadOnlyList<BlockNode> Beside(AmpleDocument doc, string clip)
    {
        ArgumentNullException.ThrowIfNull(doc);
        BlockNode? open = doc.Blocks.FirstOrDefault(b => b.Name == clip);
        if (open is null) return [];
        return [.. doc.Blocks.Where(b => b.Type == "midi-clip" && b.Name != clip && Meets(open, b)).Take(MaxClips)];
    }

    /// <summary>The grey notes of a clip.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="clip">The open clip.</param>
    /// <param name="notesOf">Gives the notes text a clip plays (plain notes, what a pipeline makes, what a melody plays), or null.</param>
    /// <returns>The notes, at most <see cref="MaxNotes"/>.</returns>
    public static IReadOnlyList<GhostNote> Of(AmpleDocument doc, string clip, Func<BlockNode, string?> notesOf)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(notesOf);
        if (doc.Blocks.FirstOrDefault(b => b.Name == clip) is not { } open) return [];
        // the roll shows the bars that the open clip hides at its start in front of the place where it begins
        double front = RollBake.SourceOf(open) == ClipNotesSource.None ? RollBars.Of(doc.Project, open).Start(ClipWindow.Hidden(open) + 1) : 0;
        double here = PlaceOf(doc, open) - front;
        List<GhostNote> found = [];
        foreach (BlockNode other in Beside(doc, clip))
        {
            if (notesOf(other) is { Length: > 0 } text && !Add(found, other.Name, text, PlaceOf(doc, other) - here, RollBars.Of(doc.Project, other))) break;
        }

        return found;
    }

    /// <summary>The grey notes of texts that begin where the open one begins: the other channels of a pattern.</summary>
    /// <param name="texts">The names and the notes.</param>
    /// <param name="bars">The bars they count in.</param>
    /// <returns>The notes, at most <see cref="MaxNotes"/>.</returns>
    public static IReadOnlyList<GhostNote> OfTexts(IEnumerable<(string Name, string Text)> texts, RollBars bars)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(bars);
        List<GhostNote> found = [];
        foreach ((string name, string text) in texts.Take(MaxClips))
        {
            if (!Add(found, name, text, 0, bars)) break;
        }

        return found;
    }

    // the notes of one text on the time of the open one; false when there are as many as are drawn
    private static bool Add(List<GhostNote> found, string name, string text, double shift, RollBars bars)
    {
        foreach (RollChain note in RollTies.Merge(NotesText.Parse(text).Notes, bars))
        {
            double start = note.Start + shift, end = start + note.Length;
            if (end <= 0) continue;
            double from = Math.Max(0, start);
            found.Add(new GhostNote(Math.Round(from, 6), Math.Round(end - from, 6), note.Head.Pitch, name));
            if (found.Count >= MaxNotes) return false;
        }

        return true;
    }

    // where the time of a clip begins, in beats of the song
    private static double PlaceOf(AmpleDocument doc, BlockNode clip) => SongPlaces.QuartersAt(doc.Project, SongPlaces.Origin(clip));

    private static bool Meets(BlockNode a, BlockNode b)
    {
        if (a.Parts.Count == 0 || b.Parts.Count == 0) return true;
        int from = a.Parts.Min(p => p.At), to = a.Parts.Max(p => p.At + p.Length);
        return b.Parts.Any(p => p.At < to && p.At + p.Length > from);
    }
}
