using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A clip that goes along with others: where it begins next, and on which track.</summary>
/// <param name="Clip">The clip.</param>
/// <param name="At">Its first bar.</param>
/// <param name="Track">Its track.</param>
internal sealed record ClipGoes(TrackClip Clip, double At, int Track);

/// <summary>Several clips of the tracks in one change: all of them are made, or none, and Undo takes them back at once.</summary>
public sealed partial class SongDocument
{
    /// <summary>Moves or copies clips of the tracks together.</summary>
    /// <param name="all">The clips and where they go.</param>
    /// <param name="copy">Whether they stay where they are too.</param>
    /// <returns>Whether it was made.</returns>
    internal bool MoveClips(IReadOnlyList<ClipGoes> all, bool copy)
    {
        ArgumentNullException.ThrowIfNull(all);
        if (all.Count == 0) return false;
        List<Func<bool>> parts = [];
        bool Changes(ClipGoes c) => copy || !TrackModel.Same(c.At, c.Clip.At);
        foreach (IGrouping<string, ClipGoes> curve in all.Where(c => c.Clip.Curve is not null).GroupBy(c => c.Clip.Key.Block))
        {
            parts.Add(() => MoveCurve([.. curve], copy));
        }

        foreach (IGrouping<string, ClipGoes> block in all.Where(c => c.Clip.Pattern is not null).GroupBy(c => c.Clip.Block))
        {
            parts.Add(() => Made(() => EditSequencerClips(
                block.Key,
                s => block.Aggregate(SongEditResult.Of(s), (made, c) => !made.Ok ? made
                    : copy ? SequenceEdits.AddClip(made.Text!, c.Clip.Pattern!, (int)c.At - c.Clip.Origin + 1, c.Track, (int)c.Clip.Span)
                    : SequenceEdits.UpdateClip(made.Text!, c.Clip.Index, (int)c.At - c.Clip.Origin + 1, c.Track, (int)c.Clip.Span)),
                block.Any(Changes) ? block.Max(c => (int)c.At - c.Clip.Origin + (int)c.Clip.Span) : null,
                SaidMany(all.Count, copy))));
        }

        foreach (IGrouping<string, ClipGoes> block in all.Where(c => c.Clip.Drum is not null && Changes(c)).GroupBy(c => c.Clip.Block))
        {
            ClipGoes[] them = [.. block];
            parts.Add(() => Made(() => EditSong(
                (t, c) => DrumClips.Edit(t, c, block.Key, them[0].Clip.Room, now =>
                {
                    if (!copy) now = them.Select(d => d.Clip.Index).OrderDescending().Aggregate(now, DrumClips.Clear);
                    return them.Aggregate(now, (made, d) => DrumClips.Paint(made, d.Clip.Drum!, (int)d.At - d.Clip.Origin + 1, (int)d.Clip.Span));
                }),
                SaidMany(all.Count, copy))));
        }

        // the last one first when they go to the right, so that none lands on the next one
        List<ClipGoes> own = [.. all.Where(c => c.Clip is { Curve: null, Pattern: null, Drum: null } && Changes(c)).OrderBy(c => c.Clip.At)];
        if (own.Count > 0 && own[0].At > own[0].Clip.At) own.Reverse();
        List<string> notes = [];
        if (!copy)
        {
            // the clips of a block on whole bars go in one change: one after the other, the first would take its notes along and the rest would not
            AmpleDocument was = ModelNow();
            foreach (IGrouping<string, ClipGoes> block in own.GroupBy(c => c.Clip.Block).OrderBy(g => was.Blocks.Any(b => b.Name == g.Key && b.Type == "midi-clip")).ToList())
            {
                if (all.Any(c => c.Clip.Block == block.Key && c.Clip.Fine) || !block.All(c => OnBar(c.At) && OnBar(c.Clip.At) && OnBar(c.Clip.Span))
                    || playlist.Layout.Lines.Any(l => l.Clips.Any(c => c.Block == block.Key && c.Fine))) continue;
                ClipGoes[] them = [.. block];
                own.RemoveAll(them.Contains);
                parts.Add(() => TogetherIn(was, block.Key, them, SaidMany(all.Count, copy), notes));
            }
        }

        foreach (ClipGoes one in own)
        {
            parts.Add(() =>
            {
                AmpleDocument doc = ModelNow();
                playlist.Show(doc, doc.Spec ?? session.Spec, LoadGroups());
                playlist.Derive();
                if (playlist.PartAt(one.Clip.Block, one.Clip.At, one.Clip.Span) is not { } index) return false;
                return Made(() =>
                {
                    if (copy) playlist.RepeatClip(one.Clip.Block, index, one.At, one.Clip.Span);
                    else playlist.ChangeClip(one.Clip.Block, index, one.At, one.Clip.Span, 0);
                });
            });
        }

        List<(string Source, double At, int Track)> wish = [.. all.Where(c => c.Clip is { Curve: null, Pattern: null }).Select(c => (c.Clip.Source, c.At, c.Track))];
        if (!copy && wish.Count > 0)
        {
            // a clip that only gets another track changes nothing else in the text
            parts.Add(() =>
            {
                EditSong((t, _) => SongEditResult.Of(t), SaidMany(all.Count, copy));
                return true;
            });
        }

        bool done = false;
        OnTracks(wish, () => done = InOneStep(parts));
        if (done) Say(string.Join(' ', notes.Distinct().Prepend(SaidMany(all.Count, copy))));
        return done;
    }

    private static bool OnBar(double at) => TrackModel.Same(at, Math.Round(at));

    // moves clips of one block; true also when they went along with the midi-clip or the instrument they belong to. was: the song before the first edit of this step
    private bool TogetherIn(AmpleDocument was, string block, IReadOnlyList<ClipGoes> them, string done, List<string> notes)
    {
        static BlockNode? In(AmpleDocument doc, string name) => doc.Blocks.FirstOrDefault(b => b.Name == name);
        if (In(was, block) is not { } node || In(ModelNow(), block) is not { } now) return false;
        List<ClipBarsWish> wishes =
        [
            .. them.Select(c => new ClipBarsWish(
                node.Parts.FindIndex(p => p.At == (int)Math.Round(c.Clip.At) && p.Length == (int)Math.Round(c.Clip.Span)), (int)Math.Round(c.At), (int)Math.Round(c.Clip.Span), Moved: true)),
        ];
        if (wishes.Any(w => w.Clip < 0)) return false;
        long before = Revision;
        SongEditResult? made = EditSong((t, context) => ArrangedClips.With(t, context, block, wishes, node.Parts), done);
        if (made?.Summary is { } note) notes.Add(note);
        return made is not null && (Revision != before || !node.Parts.Select(p => (p.At, p.Length)).SequenceEqual(now.Parts.Select(p => (p.At, p.Length))));
    }

    /// <summary>The clips of the tracks of the text there is now.</summary>
    /// <returns>The clips.</returns>
    internal IReadOnlyList<TrackClip> TracksNow() => TracksIn(ModelNow(), editor.Text);

    private static string SaidMany(int count, bool copy) => $"{(copy ? "Copied" : "Moved")} {count} clip{(count == 1 ? string.Empty : "s")}.";

    private bool Made(Action edit)
    {
        long before = Revision;
        edit();
        return Revision != before;
    }

    private bool MoveCurve(IReadOnlyList<ClipGoes> them, bool copy)
    {
        (TrackClip one, int track) = (them[0].Clip, them[0].Track);
        CurvePart curve = one.Curve!;
        if (!copy && track == one.Track && TrackModel.Same(them[0].At, one.At)) return true;
        ClipGoes[] order = [.. them.OrderBy(c => c.Clip.At)];
        bool right = !copy && order[0].At > order[0].Clip.At;
        if (right) Array.Reverse(order);
        return Made(() => EditCurveClip(one, curve, copy || track == one.Track ? null : track, now =>
        {
            IReadOnlyList<AutoPoint>? points = now;
            int shift = 0;   // a point that keeps a value still can be put before a clip: the clips after it count on
            foreach (ClipGoes c in order)
            {
                CurvePart part = c.Clip.Curve!;
                if (points is null) return null;
                int count = points.Count;
                points = copy ? CopiedFrom(now, points, part, c.At - part.Shift)
                    : TrackModel.Same(c.At, c.Clip.At) ? points : CurveClips.Moved(points, part.First + shift, part.Last + shift, c.At - c.Clip.At);
                if (!right && points is not null) shift += points.Count - count;
            }

            return points;
        }, SaidMany(them.Count, copy)));
    }

    // a copy lands beside the clips, so the points of a clip are looked up again by their bar
    private static IReadOnlyList<AutoPoint>? CopiedFrom(IReadOnlyList<AutoPoint> was, IReadOnlyList<AutoPoint> now, CurvePart part, double at)
    {
        List<double> bars = [.. now.Select(p => p.Bar)];
        (int first, int last) = (bars.IndexOf(was[part.First].Bar), bars.IndexOf(was[part.Last].Bar));
        return first < 0 || last < first ? null : CurveClips.Copied(now, first, last, at);
    }

    // several changes of the text as one step of Undo; when one is refused the text is as it was, and the reason stays in the status line
    private bool InOneStep(IReadOnlyList<Func<bool>> parts)
    {
        string text = editor.Text;
        int keep = undo.Count + (undo.Count > 0 && undo.Peek().Text == text ? 0 : 1);
        bool all = true;
        foreach (Func<bool> part in parts)
        {
            all = part();
            if (!all) break;
        }

        if (undo.Count > keep && undo.Take(undo.Count - keep).All(s => s.File is null))
        {
            while (undo.Count > keep) undo.Pop();
        }

        if (all || string.Equals(editor.Text, text, StringComparison.Ordinal)) return all;
        if (undo.Count > 0) Undo();
        redo.Clear();
        Say("The clips cannot go there together.");
        return false;
    }
}
