using System.Globalization;
using System.Windows;
using Ample.Language;

namespace Ample.Serendipity;

/// <content>The channel rack of a song: a step, a row, or one of the controls in front of it.</content>
internal sealed partial class SongRackView : IKodaTarget
{
    /// <summary>What a step is, for Koda (also in the sequencer).</summary>
    internal const string AboutStep = "A step of the pattern: a click puts a hit there or takes it away.";

    /// <inheritdoc/>
    public KodaPick? KodaAt(Point at)
    {
        if (Hit(at) is not { } hit) return null;
        RackRow row = rows[hit.Row];
        (string Block, string Name, RackRowKind Kind) key = KeyOf(row);
        int RowNow() => rows.ToList().FindIndex(r => KeyOf(r) == key);
        KodaPick Pick(KodaItem item, Func<int, Rect?> box) => new(item, this, () => RowNow() is >= 0 and var r ? box(r) : null) { Alive = () => RowNow() >= 0 };

        if (hit.Part == Part.Body && hit.Cell >= 0 && row.Steps is { } steps)
        {
            RackCell cell = steps[hit.Cell];
            string label = $"step {cell.Step + 1} of bar {cell.Bar + 1}", of = row.Pattern.Length > 0 ? $"{row.Name}, pattern {row.Pattern}" : row.Name;
            string holds = SequenceSteps.IsHit(cell.Value) ? $"a hit, written {cell.Value}" : "no hit";
            KodaItem step = KodaItems.Part("the channel rack", label, AboutStep, holds, context: of, block: row.Block);
            return Pick(step, r => rows[r].Steps is { } now && hit.Cell < now.Count ? new Rect(StepLeft(rows[r], hit.Cell), r * RowHeight, stepWidth, RowHeight) : null);
        }

        Rect? Whole(int r) => new(0, r * RowHeight, NameX + NameSize, RowHeight);   // the line of Koda ends at the name, not at the far end of the row
        string what = hit.Part switch
        {
            Part.Light => "the mute light",
            Part.Pan => HasSwing(row) ? "the swing" : "the pan",
            Part.Level => "the level",
            Part.Mix => "the mixer strip",
            _ => string.Empty,
        };
        if (what.Length > 0)
        {
            string says = Tip(hit.Row, hit.Part) ?? string.Empty;
            return Pick(KodaItems.Part("the channel rack", what, says, context: row.Name, block: row.Block), r => new Rect(0, r * RowHeight, NameX, RowHeight));
        }

        if (row.Inside)
        {
            string value = row.Steps is { Count: > 0 } all ? string.Concat(all.Take(64).Select(c => c.Value)) : row.Text;
            string kind = row.Kind == RackRowKind.Voice ? "voice" : "channel";
            return Pick(KodaItems.Part("the channel rack", row.Name, row.Why, value, $"{row.Block}, a {kind}", row.Block), Whole);
        }

        if (hit.Part == Part.Body && row.Clip is { Length: > 0 } clip) return Pick(KodaItems.Block(clip, "midi-clip"), Whole);
        return Pick(KodaItems.Block(row.Block, row.Type), Whole);
    }
}

/// <content>The tracks of the Playlist: a clip, a track or a bar of the ruler.</content>
internal sealed partial class TracksView : IKodaTarget
{
    /// <summary>Gets or sets what tells Koda about a stretch of bars, or null.</summary>
    public Func<LoopRange, KodaItem?>? KodaBars { get; set; }

    /// <inheritdoc/>
    public KodaPick? KodaAt(Point at)
    {
        if (ClipAt(at) is { } clip)
        {
            TrackClip? Now() => clips.FirstOrDefault(c => c.Block == clip.Block && c.Index == clip.Index && c.Pattern == clip.Pattern);
            return new KodaPick(KodaItems.Bar(clip.Block, clip.At, clip.Span, clip.Name), this, () => Now() is { } c ? Seen(Box(c.Track, c.At, c.Span)) : null) { Alive = () => Now() is not null };
        }

        if (at.Y < RulerHeight)
        {
            if (at.X < Names) return null;
            int bar = BarOf(at.X);
            if (loop is { } l && bar >= l.Start && bar <= l.End && KodaBars?.Invoke(l) is { } bars)
            {
                return new KodaPick(bars, this, () => Seen(new Rect(BarX(l.Start - 1), 0, Math.Max(2, BarX(l.End) - BarX(l.Start - 1)), RulerHeight)));
            }

            KodaItem ruler = KodaBars?.Invoke(new LoopRange(bar, bar)) ?? KodaItems.Arrangement(bar);
            return new KodaPick(ruler, this, () => Seen(new Rect(BarX(bar - 1), 0, Math.Max(2, BarX(bar) - BarX(bar - 1)), RulerHeight)));
        }

        int track = TrackAt(at.Y);
        if (track < 1 || track > Count) return null;
        string number = track.ToString(CultureInfo.InvariantCulture), name = names.GetValueOrDefault(track) ?? "Track " + number;
        string holds = string.Join(", ", clips.Where(c => c.Track == track).Select(c => c.Name).Distinct().Take(12));
        const string About = "A track holds clips. It has no sound of its own: a clip plays through its own block, whatever track it is on.";
        KodaItem item = KodaItems.Part("the playlist", name, About, holds.Length > 0 ? "clips " + holds : "no clips", context: "the tracks", id: number);
        return new KodaPick(item, this, () => Seen(new Rect(0, Top(track), Names, rowHeight)));
    }

    // what is under the names or the ruler, or beside the view, is out of sight
    private Rect? Seen(Rect box) => box.IntersectsWith(new Rect(RenderSize)) && box.Bottom > (box.Y < 1 ? 0 : RulerHeight) ? box : null;
}

/// <content>The sequencer: its channels and steps, and the clips of its own playlist.</content>
public sealed partial class SequencerView
{
    internal sealed partial class RackView : IKodaTarget
    {
        /// <inheritdoc/>
        public KodaPick? KodaAt(Point at)
        {
            int row = (int)(at.Y / RowHeight);
            if (owner.Sequence is not { } seq || at.Y < 0 || row >= seq.Channels.Count) return null;
            SeqChannel channel = seq.Channels[row];
            int Now() => owner.Sequence?.Channels.ToList().FindIndex(c => c.Name == channel.Name) ?? -1;
            string pattern = owner.Pattern is { } p ? $"{channel.Name}, pattern {p}" : channel.Name;
            if (at.X >= CardWidth && channel.Type == "drum" && Cells(row).FirstOrDefault(c => at.X >= c.Box.X - 1 && at.X <= c.Box.Right + 1) is { Box.Width: > 0 } cell)
            {
                return new KodaPick(
                    KodaItems.Part("the sequencer", $"step {cell.Step + 1} of bar {cell.Bar + 1}", SongRackView.AboutStep, context: pattern),
                    this,
                    () => Now() is >= 0 and var r ? Cells(r).FirstOrDefault(c => c.Bar == cell.Bar && c.Step == cell.Step).Box is { Width: > 0 } box ? box : null : null)
                {
                    Alive = () => Now() >= 0,
                };
            }

            string settings = string.Join(", ", channel.Settings.Take(12).Select(s => $"{s.Key} {s.Value}"));
            return new KodaPick(
                KodaItems.Part("the sequencer", channel.Name, "A channel plays one sound, in every pattern of this block.", settings, context: $"a {channel.Type} channel"),
                this,
                () => Now() is >= 0 and var r ? new Rect(0, r * RowHeight, CardWidth, RowHeight) : null)
            {
                Alive = () => Now() >= 0,
            };
        }
    }

    internal sealed partial class PlaylistView : IKodaTarget
    {
        /// <inheritdoc/>
        public KodaPick? KodaAt(Point at)
        {
            if (owner.Sequence is not { } seq || ClipAt(at) is not (>= 0 and var hit)) return null;
            SeqClip clip = seq.Clips[hit];
            KodaItem item = KodaItems.Part(
                "the playlist of the sequencer", clip.Pattern, "A clip plays its pattern on these bars.", $"bar {clip.At} for {clip.Bars}",
                context: $"track {clip.Track}", id: clip.At.ToString(CultureInfo.InvariantCulture));
            return new KodaPick(item, this, () => ClipBox(clip)) { Alive = () => owner.Sequence?.Clips.Contains(clip) == true };
        }
    }
}
