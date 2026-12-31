using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>Bars inside a clip in which no note begins, because what gives its notes has no clip there.</summary>
/// <param name="At">The first bar of the song (1-based).</param>
/// <param name="Length">The length in bars.</param>
/// <param name="By">The blocks that give the notes and have no clip there, the one the notes come from first.</param>
public sealed record NoteGap(int At, int Length, IReadOnlyList<string> By);

/// <summary>
/// Where a clip of an instrument gets no notes because of a gap in what gives them (<see cref="GapNotes"/>), for the Playlist. Only what the text says for certain: with several sources
/// (<c>a.notes |&gt; merge(b.notes)</c>) all of them have a gap there, and a formula that moves notes is not read. Notes that are over say nothing here; that is
/// <see cref="ClipSilence"/>. The browser twin is <c>web/lib/note-gaps.mjs</c>; <c>spec-tests/clip-placements/note-gaps.json</c> holds both to it. @ample:note-gaps
/// </summary>
public static partial class NoteGaps
{
    private static readonly IReadOnlyDictionary<int, IReadOnlyList<string>> None = new Dictionary<int, IReadOnlyList<string>>();

    /// <summary>The bars of a clip in which its instrument gets no notes.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="instrument">The name of the block that plays the clip.</param>
    /// <param name="at">The first bar of the clip in the song.</param>
    /// <param name="length">Its length in bars.</param>
    /// <returns>The bars inside the clip, joined where they follow each other with the same blocks; empty when there are none.</returns>
    public static IReadOnlyList<NoteGap> Of(AmpleDocument doc, string instrument, int at, int length) => In(doc)(instrument, at, length);

    /// <summary>Reads a song once, for all the clips of a Playlist.</summary>
    /// <param name="doc">The song.</param>
    /// <returns><see cref="Of(AmpleDocument, string, int, int)"/> for an instrument, the first bar of its clip and the length in bars.</returns>
    public static Func<string, int, int, IReadOnlyList<NoteGap>> In(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        Dictionary<string, BlockNode> blocks = ByName(doc.Blocks);
        int version = AmpleVersions.Of(doc);
        return (instrument, at, length) => InClip(blocks, version, instrument, at, length);
    }

    /// <summary>
    /// The bars in which a block gets no notes because of a gap in what gives them, as the Playlist draws them: a guitar stops its last strum there. An empty bar of a clip that is placed
    /// there is none of them.
    /// </summary>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="version">The version of the song.</param>
    /// <param name="instrument">The block that plays the notes.</param>
    /// <returns>The bars in order, counted as the notes count them: 1 is the first bar of the first clip of the block.</returns>
    public static IReadOnlyList<int> SilentBars(IReadOnlyList<BlockNode> blocks, int version, BlockNode instrument)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(instrument);
        return [.. Feed(instrument, ByName(blocks), version, []).Keys.Order()];
    }

    private static Dictionary<string, BlockNode> ByName(IReadOnlyList<BlockNode> all)
    {
        Dictionary<string, BlockNode> blocks = new(StringComparer.Ordinal);
        foreach (BlockNode b in all.Where(b => !b.Skipped)) blocks.TryAdd(b.Name, b);
        return blocks;
    }

    private static List<NoteGap> InClip(Dictionary<string, BlockNode> blocks, int version, string instrument, int at, int length)
    {
        if (!blocks.TryGetValue(instrument, out BlockNode? block) || GapNotes.Gives(block) || SoundsWithoutNotes(block) || block.Parts.Any(p => p.Auto)) return [];
        IReadOnlyDictionary<int, IReadOnlyList<string>> silent = Feed(block, blocks, version, []);
        if (silent.Count == 0) return [];
        // the notes count from the first clip of the block; a tracker that begins again reads them from their first bar in every clip
        int origin = block.Type == "tracker" && ClipPlaces.Restarts(block) ? at : block.Parts.Count > 0 ? block.Parts.Min(p => p.At) : 1;
        List<NoteGap> gaps = [];
        for (int bar = at; bar < at + length; bar++)
        {
            if (!silent.TryGetValue(bar - origin + 1, out IReadOnlyList<string>? by)) continue;
            if (gaps.Count > 0 && gaps[^1] is { } last && last.At + last.Length == bar && last.By.SequenceEqual(by)) gaps[^1] = last with { Length = last.Length + 1 };
            else gaps.Add(new NoteGap(bar, 1, by));
        }

        return gaps;
    }

    // a block that has something of its own to play next to the notes: a drum voice with a pattern, a tracker that plays its patterns
    private static bool SoundsWithoutNotes(BlockNode block)
    {
        string Value(string name) => (block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"').Trim();
        return (block.Type == "drum-voice" && Value("pattern").Length > 0) || (block.Type == "tracker" && Value("play") is "patterns" or "both");
    }

    // the bars, counted in the time of the notes, in which the one notes input of a block gets nothing
    private static IReadOnlyDictionary<int, IReadOnlyList<string>> Feed(BlockNode block, Dictionary<string, BlockNode> blocks, int version, HashSet<string> seen)
    {
        FromLine[] feeds = [.. block.Froms.Where(f => !f.Disabled && f.Input == "notes")];
        return feeds is [{ Output: "notes" } one] && blocks.TryGetValue(one.Block, out BlockNode? giver) ? Given(giver, blocks, version, seen) : None;
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<string>> Given(BlockNode giver, Dictionary<string, BlockNode> blocks, int version, HashSet<string> seen)
    {
        if (!GapNotes.Gives(giver) || seen.Count > 1000 || giver.Parts.Any(p => p.Auto) || giver.Flags.Contains("disabled") || !seen.Add(giver.Name)) return None;
        Dictionary<int, IReadOnlyList<string>> silent = giver.Type == "midi-clip"
            ? new(Behind(Sources(giver, blocks, version, seen), ClipWindow.Hidden(giver)))
            : new(Feed(giver, blocks, version, seen));
        // a clip whose notes begin again at every placement has none in between, in every version
        if (GapNotes.SilencesIn(giver, version) || (giver.Type == "midi-clip" && ClipPlaces.Restarts(giver)))
        {
            foreach (int bar in GapNotes.GapBars(giver)) silent[bar] = [.. silent.GetValueOrDefault(bar) ?? [], giver.Name];
        }

        seen.Remove(giver.Name);
        return silent;
    }

    // a clip that hides bars at its start (ClipWindow) hears what comes in that many bars earlier; what falls before bar 1 is not heard. Its own gaps stay where they are
    private static IEnumerable<KeyValuePair<int, IReadOnlyList<string>>> Behind(IReadOnlyDictionary<int, IReadOnlyList<string>> silent, int hidden) =>
        hidden == 0 ? silent : silent.Where(p => p.Key > hidden).Select(p => KeyValuePair.Create(p.Key - hidden, p.Value));

    // the clips a formula takes together without moving a note: silent where every one of them is
    private static IReadOnlyDictionary<int, IReadOnlyList<string>> Sources(BlockNode clip, Dictionary<string, BlockNode> blocks, int version, HashSet<string> seen)
    {
        // notes that begin again (loop, placements restart) do not stay in the bar of the clip they come from
        if (ClipPlaces.Restarts(clip) || (ClipLoop.TryParse(clip.Parameters.LastOrDefault(p => p.Name == "loop")?.Value, out ClipLoop? loop) && loop is { Plays: > 1 })) return None;
        string notes = clip.NotesFormula ?? clip.Parameters.LastOrDefault(p => p.Name == "notes")?.Value ?? string.Empty;
        if (Together().Match(notes) is not { Success: true } formula) return None;
        Dictionary<int, IReadOnlyList<string>>? all = null;
        foreach (Match name in SourceName().Matches(formula.Value))
        {
            IReadOnlyDictionary<int, IReadOnlyList<string>> one = blocks.TryGetValue(name.Groups[1].Value, out BlockNode? source) ? Given(source, blocks, version, seen) : None;
            all = all is null ? new(one) : all.Where(p => one.ContainsKey(p.Key)).ToDictionary(p => p.Key, IReadOnlyList<string> (p) => [.. p.Value.Union(one[p.Key])]);
        }

        return all ?? None;
    }

    [GeneratedRegex(@"^\s*[\w-]+\.notes(\s*\|>\s*(merge\(\s*[\w-]+\.notes\s*\)|transpose\([^()]*\)))*\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Together();

    [GeneratedRegex(@"([\w-]+)\.notes", RegexOptions.CultureInvariant)]
    private static partial Regex SourceName();
}
