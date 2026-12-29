using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the muted tracks do to the lines of the song, which are what can be silent while it plays.</summary>
/// <param name="Lines">The ids of the lines whose clips all lie on muted tracks.</param>
/// <param name="Partly">How many lines also have a clip on a track that is heard: they go on, and only Hear leaves their muted clips out.</param>
internal sealed record TrackMutes(IReadOnlySet<string> Lines, int Partly)
{
    /// <summary>Gets the mutes without a muted track.</summary>
    public static TrackMutes None { get; } = new(new HashSet<string>(), 0);

    /// <summary>Works out which lines are silent.</summary>
    /// <param name="lines">The lines of the Playlist.</param>
    /// <param name="clips">The clips on the tracks.</param>
    /// <param name="muted">The muted tracks.</param>
    /// <returns>The lines.</returns>
    public static TrackMutes Of(IReadOnlyList<PlaylistLine> lines, IReadOnlyList<TrackClip> clips, IReadOnlySet<int> muted)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (muted.Count == 0) return None;
        HashSet<string> silent = new(StringComparer.Ordinal);
        int partly = 0;
        foreach (PlaylistLine line in lines)
        {
            // a curve makes no sound of its own: the track it lies on says nothing about the line
            List<bool> marks = [.. clips.Where(c => c.Curve is null && line.Blocks.Contains(c.Source)).Select(c => muted.Contains(c.Track))];
            if (marks.Count == 0 || !marks.Contains(true)) continue;
            if (marks.Contains(false)) partly++;
            else silent.Add(line.Id);
        }

        return new TrackMutes(silent, partly);
    }
}

/// <summary>A clip on a free track of the Playlist.</summary>
/// <param name="Track">The track, from 1.</param>
/// <param name="Block">The block whose part it is.</param>
/// <param name="Index">Which part, or which clip of a sequence, from 0.</param>
/// <param name="Source">The block that is heard: the block itself, or the instrument its notes go to.</param>
/// <param name="At">The bar it begins at, from 1.</param>
/// <param name="Span">Its length in bars.</param>
/// <param name="Name">The name on it.</param>
internal sealed record TrackClip(int Track, string Block, int Index, string Source, double At, double Span, string Name)
{
    /// <summary>Gets the pattern of a sequencer it plays, or null for a part of a block.</summary>
    public string? Pattern { get; init; }

    /// <summary>Gets the pattern of a drums block it plays (<see cref="DrumPatternSet.Main"/> for the pattern line), or null: such a clip is a section of the song line of the block.</summary>
    public string? Drum { get; init; }

    /// <summary>Gets the bars of the whole block, for a clip of a drums block.</summary>
    public int Room { get; init; }

    /// <summary>Gets the name a pattern has in the list of patterns, or null for the row of the block itself.</summary>
    public string? Listed => Pattern ?? (Drum == DrumPatternSet.Main ? null : Drum);

    /// <summary>Gets the stretch of a curve it shows, or null for a clip with sound.</summary>
    public CurvePart? Curve { get; init; }

    /// <summary>Gets the colour the pattern has (<c>#rrggbb</c>), or null.</summary>
    public string? Colour { get; init; }

    /// <summary>Gets the first bar of the sequencer, for a clip of a sequence.</summary>
    public int Origin { get; init; } = 1;

    /// <summary>Gets a value indicating whether the block has no place in the song: it plays all of it, and its clip cannot move in time.</summary>
    public bool Whole { get; init; }

    /// <summary>Gets a value indicating whether it can begin inside a bar.</summary>
    public bool Fine { get; init; }

    /// <summary>Gets where it ends.</summary>
    public double End => At + Span;

    /// <summary>Gets what tells it from the other clips.</summary>
    public (string Block, int Index, bool Sequence) Key => (Curve is { } own ? CurveClips.Key(Block, own.Parameter) : Block, Index, Pattern is not null);
}

/// <summary>
/// Which clip lies on which free track. The song says it in its view block (<c>on 2 bass 5</c>) and a sequence in its own clips (<c>track=2</c>); a block the song says
/// nothing about has the first track that is still empty. A track changes no sound.
/// </summary>
internal static class TrackModel
{
    /// <summary>The clips of a song on their tracks.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="layout">Its lines.</param>
    /// <param name="view">Its view block.</param>
    /// <param name="sequenceOf">Gives the text of the sequence of a sequencer, or null.</param>
    /// <returns>The clips.</returns>
    public static IReadOnlyList<TrackClip> Of(AmpleDocument doc, PlaylistLayout layout, ViewData view, Func<BlockNode, string?> sequenceOf)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(sequenceOf);
        Dictionary<string, BlockNode> blocks = doc.Blocks.GroupBy(b => b.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        List<TrackClip> clips = [];
        HashSet<(string, int)> seen = [];   // notes that two instruments play are one clip
        foreach (PlaylistClip clip in layout.Lines.SelectMany(l => l.Clips))
        {
            if (!seen.Add((clip.Block, clip.Index))) continue;
            if (blocks.GetValueOrDefault(clip.Block) is { Type: "sequencer", Parts.Count: <= 1 } node && Patterns(node, sequenceOf) is { Count: > 0 } inside)
            {
                clips.AddRange(inside);
                continue;
            }

            if (blocks.GetValueOrDefault(clip.Block) is { Type: "drums" } drums && !clip.Fine && DrumClips.Of(drums, (int)Math.Round(clip.Span)) is { } sections)
            {
                bool rests = DrumClips.Rests(drums);
                int from = (int)Math.Round(clip.Start);
                clips.AddRange(DrumPatternSet.Ranges(sections).Where(s => !rests || s.Section.Name != DrumPatternSet.Rest).Select(s => new TrackClip(
                    TrackBefore(view.Places, clip.Block, from + s.Start - 1), clip.Block, s.Index, clip.Source, from + s.Start - 1, s.Section.Bars,
                    s.Section.Name == DrumPatternSet.Main ? clip.Block : s.Section.Name)
                { Drum = s.Section.Name, Origin = from, Room = (int)Math.Round(clip.Span) }));
                continue;
            }

            clips.Add(new TrackClip(ViewTracks.TrackOf(view.Places, clip.Block, clip.Start) ?? 0, clip.Block, clip.Index, clip.Source, clip.Start, clip.Span,
                clip.Name.Length > 0 ? clip.Name : clip.Source)
            { Whole = clip.Implicit, Fine = clip.Fine });
        }

        HashSet<int> used = [.. clips.Select(c => c.Track), .. view.Tracks.Keys.Select(k => int.Parse(k, System.Globalization.CultureInfo.InvariantCulture))];
        Dictionary<string, int> given = new(StringComparer.Ordinal);
        int next = 1;
        for (int i = 0; i < clips.Count; i++)
        {
            if (clips[i].Track > 0) continue;
            if (!given.TryGetValue(clips[i].Block, out int track))
            {
                while (next < ViewTracks.Last && used.Contains(next)) next++;
                given[clips[i].Block] = track = next;
                used.Add(track);
            }

            clips[i] = clips[i] with { Track = track };
        }

        return clips;
    }

    /// <summary>
    /// The clips after an edit on the tracks they had: a clip at the same bar stays, a clip that moved takes its track along, and a new one goes to the track of its block.
    /// </summary>
    /// <param name="before">The clips before the edit.</param>
    /// <param name="after">The clips after it.</param>
    /// <param name="to">The clips the edit was about, with the track they go to.</param>
    /// <returns>The clips after the edit.</returns>
    public static IReadOnlyList<TrackClip> Keep(IReadOnlyList<TrackClip> before, IReadOnlyList<TrackClip> after, IReadOnlyList<(string Source, double At, int Track)> to)
    {
        List<TrackClip> old = [.. before.Where(c => c.Pattern is null)];
        TrackClip[] made = [.. after];
        List<int> waiting = [];
        for (int i = 0; i < made.Length; i++)
        {
            TrackClip clip = made[i];
            if (clip.Pattern is not null) continue;
            int same = old.FindIndex(c => c.Source == clip.Source && Same(c.At, clip.At));
            if (same >= 0)
            {
                made[i] = clip with { Track = old[same].Track };
                old.RemoveAt(same);
            }
            else
            {
                waiting.Add(i);
            }
        }

        foreach (int i in waiting)
        {
            int moved = old.FindIndex(c => c.Source == made[i].Source);
            int? track = moved >= 0 ? old[moved].Track : before.LastOrDefault(c => c.Pattern is null && c.Source == made[i].Source)?.Track;
            if (track is { } own) made[i] = made[i] with { Track = own };
            if (moved >= 0) old.RemoveAt(moved);
        }

        for (int i = 0; i < made.Length; i++)
        {
            foreach ((string source, double at, int track) in to)
            {
                if (made[i].Pattern is null && made[i].Source == source && Same(made[i].At, at)) made[i] = made[i] with { Track = track };
            }
        }

        return made;
    }

    /// <summary>Whether an edit can have moved clips: the first lines of the blocks changed, or a place of a clip inside a bar did.</summary>
    /// <param name="before">The song before it.</param>
    /// <param name="after">The song after it.</param>
    /// <returns>True when it can.</returns>
    public static bool MovesClips(string before, string after)
    {
        static IEnumerable<string> Of(string text) => text.Split('\n').Select(l => l.TrimEnd('\r'))
            .Where(l => (l.Length > 0 && !char.IsWhiteSpace(l[0]) && l[0] is not ('#' or '}')) || l.Contains("of=clip", StringComparison.Ordinal) || l.Contains(" by ", StringComparison.Ordinal)
                || l.AsSpan().TrimStart().StartsWith("song ", StringComparison.Ordinal));
        return !Of(before).SequenceEqual(Of(after), StringComparer.Ordinal);
    }

    /// <summary>What the view block says about clips; a sequence keeps the tracks of its own clips.</summary>
    /// <param name="clips">The clips.</param>
    /// <returns>The places.</returns>
    public static IReadOnlyList<ViewPlace> Places(IEnumerable<TrackClip> clips) => [.. clips.Where(c => c.Pattern is null).Select(c => new ViewPlace(c.Track, c.Block, c.At))];

    /// <summary>Whether two bars are the same place.</summary>
    /// <param name="a">A bar.</param>
    /// <param name="b">Another.</param>
    /// <returns>True when they are.</returns>
    public static bool Same(double a, double b) => Math.Abs(a - b) < 1e-6;

    // a section that got another place in the text has the track of the clip of the block before it
    private static int TrackBefore(IReadOnlyList<ViewPlace> places, string block, int at) =>
        ViewTracks.TrackOf(places, block, at)
        ?? places.Where(p => p.Block == block && p.At is not null).OrderBy(p => p.At > at).ThenBy(p => Math.Abs(p.At!.Value - at)).FirstOrDefault()?.Track ?? 0;

    private static List<TrackClip>? Patterns(BlockNode node, Func<BlockNode, string?> sequenceOf)
    {
        try
        {
            if (sequenceOf(node) is not { } text) return null;
            SequenceFile seq = SequenceFile.Parse(text);
            int start = node.Parts.Count > 0 ? node.Parts[0].At : 1;
            return [.. seq.Clips.Select((c, i) => new TrackClip(Math.Clamp(c.Track, 1, ViewTracks.Last), node.Name, i, node.Name, start + c.At - 1, c.Bars, c.Pattern)
            {
                Pattern = c.Pattern,
                Colour = seq.Patterns.FirstOrDefault(p => p.Name == c.Pattern)?.Color is { Length: > 0 } colour ? colour : null,
                Origin = start,
            })];
        }
        catch (AmpleException)
        {
            return null;   // the block is one clip then, and the rack says what is wrong
        }
    }
}
