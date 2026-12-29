using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Clips on a track that touch and play the same become one clip.</summary>
public sealed partial class SongDocument
{
    /// <summary>Joins clips of the tracks: every row of clips of one pattern or block that touch. All of it is one step of Undo.</summary>
    /// <param name="all">The clips.</param>
    /// <returns>Whether something was joined.</returns>
    internal bool JoinClips(IReadOnlyList<TrackClip> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        List<TrackClip[]> rows = [.. all.Where(c => c is { Curve: null, Whole: false, Fine: false }).GroupBy(c => (c.Track, c.Block, c.Pattern, c.Drum)).SelectMany(Touching)];
        if (rows.Count == 0)
        {
            Say("No clips of one pattern touch.");
            return false;
        }

        // the lengths come from the text: the list beside the tracks is only made while it is seen
        IReadOnlyList<PatternItem> patterns = PatternsNow();
        foreach (TrackClip[] row in rows)
        {
            // a pattern begins again in every clip, so all but the last one end with the pattern
            if ((row[0].Pattern ?? row[0].Drum) is not { } pattern) continue;
            int length = patterns.FirstOrDefault(i => i.Block == row[0].Block && (i.Pattern ?? DrumPatternSet.Main) == pattern)?.Bars ?? 1;
            if (row.SkipLast(1).All(c => c.Span % Math.Max(1, length) == 0)) continue;
            Say($"{row[0].Name} is {length} bars long and begins again in every clip, so one clip would play something else.");
            return false;
        }

        string said = $"Joined {rows.Sum(r => r.Length)} clips to {rows.Count}.";
        List<Func<bool>> parts = [];
        foreach (IGrouping<string, TrackClip[]> block in rows.GroupBy(r => r[0].Block))
        {
            // the last row first, so that the numbers of the others stay right
            TrackClip[][] them = [.. block.OrderByDescending(r => r.Max(c => c.Index))];
            TrackClip first = them[0][0];
            if (first.Pattern is not null) parts.Add(() => Made(() => EditSequencerClips(block.Key, s => JoinedInSequence(s, them), null, said)));
            else if (first.Drum is not null) parts.Add(() => Made(() => EditSong((t, c) => DrumClips.Edit(t, c, block.Key, first.Room, now => JoinedSections(now, them)), said)));
            else foreach (TrackClip[] row in them) parts.Add(() => Made(() => EditSong((t, c) => ClipJoin.Join(t, c, block.Key, [.. row.Select(x => (int)x.At)]), said)));
        }

        bool done = false;
        OnTracks([.. rows.Where(r => r[0].Pattern is null).Select(r => (r[0].Source, r[0].At, r[0].Track))], () => done = InOneStep(parts));
        if (done) Say(said);
        return done;
    }

    private IReadOnlyList<PatternItem> PatternsNow()
    {
        (AmpleDocument doc, string text) = (ModelNow(), editor.Text);
        PlaylistLayout layout = PlaylistModel.Derive(doc, doc.Spec ?? session.Spec, LoadGroups(), PlaylistViewLines.Read(doc.Lines));
        return PatternList.Of(doc, layout, TracksIn(doc, text), n => SequenceOf(text, n));
    }

    private static IEnumerable<TrackClip[]> Touching(IEnumerable<TrackClip> clips)
    {
        List<TrackClip> row = [];
        foreach (TrackClip clip in clips.OrderBy(c => c.At))
        {
            if (row.Count > 0 && !TrackModel.Same(row[^1].End, clip.At))
            {
                if (row.Count > 1) yield return [.. row];
                row = [];
            }

            row.Add(clip);
        }

        if (row.Count > 1) yield return [.. row];
    }

    private static SongEditResult JoinedInSequence(string sequence, IReadOnlyList<TrackClip[]> rows)
    {
        // the others go first: a clip does not grow over a clip that is still there
        int[] gone = [.. rows.SelectMany(r => r.Skip(1)).Select(c => c.Index)];
        SongEditResult made = TrackPreview.WithoutClips(sequence, gone);
        foreach (TrackClip[] row in rows)
        {
            if (!made.Ok) break;
            int index = row[0].Index - gone.Count(i => i < row[0].Index);
            made = SequenceEdits.UpdateClip(made.Text!, index, bars: (int)row.Sum(c => c.Span));
        }

        return made;
    }

    private static IReadOnlyList<PatternSection> JoinedSections(IReadOnlyList<PatternSection> now, IReadOnlyList<TrackClip[]> rows)
    {
        List<PatternSection> made = [.. now];
        foreach (TrackClip[] row in rows)
        {
            int at = row[0].Index;
            made[at] = made[at] with { Bars = (int)row.Sum(c => c.Span) };
            made.RemoveRange(at + 1, row.Length - 1);
        }

        return made;
    }
}
