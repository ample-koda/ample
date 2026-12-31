using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Clips that begin or end inside a bar (issue 52): the grid of the Playlist, Alt for the finest step, and one road from a drag, a key or a menu to the song. A change that needs whole bars
/// only goes the way it always went (the placement in the header of the block); any other is the whole list of clips of the block (<see cref="ClipRepeats.Layout"/>). Twin: clip-spots.mjs and
/// the clips of playlist-actions.js. @ample:clip-spots
/// </summary>
public sealed partial class PlaylistView
{
    private static readonly (string Name, double Beats)[] Grids = [("Bar", 0), ("Beat", 1), ("1/2 beat", 0.5), ("1/4 beat", 0.25)];
    private const double FreeBeats = 1.0 / 16;   // with Alt
    private int grid;   // the place in Grids

    /// <summary>Raised to give a block other clips, with places inside a bar: the block, all its clips and what the status line says.</summary>
    public event Action<string, IReadOnlyList<ClipWish>, string>? ClipsLayoutRequested;

    // whether a clip may begin inside a bar: where a placed clip plays its pattern again, in a song whose bars are all as long
    private bool FinePlaces => Repeats && axis.Even;

    private double BarBeats => axis.BeatsIn(0);

    private double GridBars => FinePlaces && Grids[grid].Beats > 0 ? Grids[grid].Beats / BarBeats : 1;

    /// <summary>Gets the names of the grids.</summary>
    internal static IReadOnlyList<string> GridNames { get; } = [.. Grids.Select(g => g.Name)];

    /// <summary>Gets or sets the grid that clips are dragged on, a place in <see cref="GridNames"/>.</summary>
    internal int GridIndex
    {
        get => grid;
        set
        {
            grid = Math.Clamp(value, 0, Grids.Length - 1);
            GridChanged?.Invoke();
        }
    }

    /// <summary>Raised when another grid is chosen.</summary>
    internal event Action? GridChanged;

    /// <summary>Gets the step of a drag now, in bars: that of the grid, or the finest one with Alt.</summary>
    internal double DragStep => StepBars;

    /// <summary>Gets a value indicating whether a clip may begin inside a bar in this song.</summary>
    internal bool HasFinePlaces => FinePlaces;

    private double FreeBars => FinePlaces ? FreeBeats / BarBeats : 1;

    // the step of a drag now
    private double StepBars => FinePlaces && (Keyboard.Modifiers & ModifierKeys.Alt) != 0 ? FreeBars : GridBars;

    private static bool Whole(double bars) => Math.Abs(bars - Math.Round(bars)) < 1e-6;

    // a place on the grid of whole bars and parts of them, counted from bar 1
    private static double OnGrid(double at, double step) => Tidy(1 + (Math.Round((at - 1) / step) * step));

    private static double Tidy(double bars) => Whole(bars) ? Math.Round(bars) : bars;

    // the place and the length of a dragged edge or clip
    private (double At, double Length) Dragged(Drag d, double bar)
    {
        double step = StepBars, moved = bar - d.GrabBar, end = d.OrigAt + d.OrigLength, last = TimelineEdits.MaxBar + 1;
        double Free(double to) => step >= 1 && Whole(d.OrigAt) && Whole(d.OrigLength) ? to : OnGrid(to, step);
        if (step >= 1 && Whole(d.OrigAt) && Whole(d.OrigLength)) moved = Math.Round(moved);
        double least = FreeBars;
        List<(double At, double End)> others = OthersOf(d.Block, d.Copy ? -1 : d.Index);   // a copy also stays clear of the clip it is made from
        (double At, double Length) Flow(double at, double to)
        {
            (at, to) = ClipRoom.Flowing(others, (d.OrigAt, end), (at, to), Math.Max(last, end));
            return (at, to - at);
        }

        bool flows = Flows(d.Block, others, d.Copy ? null : (d.OrigAt, end));
        switch (d.Mode)
        {
            case DragMode.Move:
                double to = Math.Clamp(Free(d.OrigAt + moved), 1, Math.Max(1, Math.Max(last, end) - d.OrigLength));
                if (d.Copy && to == d.OrigAt) return (d.OrigAt, d.OrigLength);   // not dragged a step yet: no copy
                if (flows && Whole(to)) return Flow(to, to + d.OrigLength);
                return (Tidy(ClipRoom.Moved(others, d.OrigAt, d.OrigLength, to, Math.Max(last, end), d.Copy)), d.OrigLength);
            case DragMode.Start:
                double start = Math.Clamp(Free(d.OrigAt + moved), 1, end - least);
                if (flows && Whole(start)) return Flow(start, end);
                start = Tidy(ClipRoom.Start(others, d.OrigAt, end, start));
                return (start, Tidy(end - start));
            default:
                double stop = Math.Clamp(Free(end + moved), d.OrigAt + least, Math.Max(last, end));
                if (flows && Whole(stop)) return Flow(d.OrigAt, stop);
                return (d.OrigAt, Tidy(ClipRoom.End(others, d.OrigAt, end, stop) - d.OrigAt));
        }
    }

    // whether the clips of a block may lie over each other by a part: a sound file that begins again in every clip, all of them on whole bars. Its only clip gets that word with its first copy
    private bool Flows(string block, List<(double At, double End)> others, (double At, double End)? own) =>
        pendingDoc?.Blocks.FirstOrDefault(b => b.Name == block) is { Type: "import-audio" } node
        && (ClipPlaces.Restarts(node) || (own is null && others.Count == 1))
        && others.All(o => Whole(o.At) && Whole(o.End)) && (own is not { } c || (Whole(c.At) && Whole(c.End)))
        && ClipPlaces.InTurn(own is { } clip ? others.Append(clip) : others);

    // where a key puts a clip
    private (int At, int Length) KeyRoom(PlaylistClip clip, int at, int length)
    {
        List<(double At, double End)> others = OthersOf(clip.Block, clip.Index);
        double end = clip.At + clip.Length, last = Math.Max(TimelineEdits.MaxBar + 1, end);
        if (Flows(clip.Block, others, (clip.At, end)))
        {
            (double to, double stop) = ClipRoom.Flowing(others, (clip.At, end), (at, at + length), last);
            return ((int)to, (int)(stop - to));
        }

        return length == clip.Length ? ((int)ClipRoom.Moved(others, clip.At, length, at, last), length) : (at, (int)ClipRoom.End(others, clip.At, end, at + length) - at);
    }

    // the bars a clip shares with the clip before it, when one flows into the other (0: none)
    private double FadeOf(PlaylistLine line, PlaylistClip clip)
    {
        (double at, double length) = Placement(clip);
        if (clip.Fine || !IsSoundFile(clip.Block)) return 0;
        List<(double At, double End)> others = [.. line.Clips.Where(c => c.Block == clip.Block && c.Index != clip.Index).Select(Placement).Select(p => (p.At, p.At + p.Length))];
        if (!others.Any(o => o.At < at && o.End > at) || !Flows(clip.Block, others, (at, at + length))) return 0;
        return others.Where(o => o.At < at).Max(o => o.End) - at;
    }

    // the crossfade over the bars two clips share: the line of the one that goes and of the one that comes
    private void DrawFade(DrawingContext dc, Row row, PlaylistLine line, PlaylistClip clip, Rect box)
    {
        if (FadeOf(line, clip) is not (> 0 and var bars)) return;
        Rect shared = ClipRect(row, Placement(clip).At, bars);
        double head = box.Height < 20 ? 0 : StudioMaterials.On ? StudioSizes.ClipHead + 1 : 14, left = Math.Max(shared.Left, HeaderWidth), top = box.Top + head, bottom = box.Bottom - 1;
        if (shared.Right <= left || bottom <= top) return;
        dc.PushClip(new RectangleGeometry(new Rect(left, top, shared.Right - left, bottom - top)));
        dc.DrawLine(FadePen, new Point(shared.Left, bottom), new Point(shared.Right, top));
        dc.DrawLine(FadePen, new Point(shared.Left, top), new Point(shared.Right, bottom));
        dc.Pop();
    }

    private static readonly Pen FadePen = Frozen(new Pen(StudioMaterials.LightInkBrush, 1.5));

    private static Pen Frozen(Pen pen)
    {
        pen.Freeze();
        return pen;
    }

    /// <summary>Where a clip would stand after a drag, for a test: the same road as the mouse.</summary>
    /// <param name="block">The block.</param>
    /// <param name="index">The place of the clip in it.</param>
    /// <param name="edge">Which part is held: -1 its beginning, 1 its end, 0 the whole clip.</param>
    /// <param name="bars">How far it is dragged.</param>
    /// <param name="copy">Whether it is dragged as a copy.</param>
    /// <returns>The place and the length.</returns>
    internal (double At, double Length) DraggedBy(string block, int index, int edge, double bars, bool copy = false)
    {
        PlaylistClip clip = ClipsOf(block)!.First(c => c.Index == index);
        DragMode mode = edge < 0 ? DragMode.Start : edge > 0 ? DragMode.End : DragMode.Move;
        return Dragged(new Drag(block, index, mode, 0, clip.Start, clip.Span, clip.Start, clip.Span, copy), bars);
    }

    /// <summary>What the mouse holds at a place of the first line, for a test.</summary>
    /// <param name="bar">The place in bars.</param>
    /// <returns>The clip and the part of it: -1 its beginning, 1 its end, 0 the whole clip; null without one.</returns>
    internal (int Index, int Edge)? HeldAt(double bar)
    {
        Row line = rows.First(r => r.Kind == RowKind.Line);
        return ClipAt(new Point(BarX(bar - 1), RowTop(line) + (line.Height / 2))) is not { } hit ? null : (hit.Clip.Index, hit.Mode switch { DragMode.Start => -1, DragMode.End => 1, _ => 0 });
    }

    // where the other clips of a block begin and end
    private List<(double At, double End)> OthersOf(string block, int index) =>
        [.. (ClipsOf(block) ?? []).Where(c => c.Index != index).Select(c => (c.Start, c.Start + c.Span))];

    private ClipSpot SpotOf(double at) => ClipSpot.Of((long)Math.Round((at - 1) * BarBeats * NotePipeline.Beat), BarMicros);

    private long BarMicros => (long)Math.Round(BarBeats * NotePipeline.Beat);

    private long LengthOf(double bars) => (long)Math.Round(bars * BarBeats * NotePipeline.Beat);

    /// <summary>How a place is said: "bar 9", or "bar 9, beat 3".</summary>
    /// <param name="at">The place in bars.</param>
    /// <returns>The words.</returns>
    internal string SaidPlace(double at)
    {
        ClipSpot spot = SpotOf(at);
        return spot.In == 0
            ? string.Create(CultureInfo.InvariantCulture, $"bar {spot.Bar}")
            : string.Create(CultureInfo.InvariantCulture, $"bar {spot.Bar}, beat {(spot.In / (double)NotePipeline.Beat) + 1:0.###}");
    }

    /// <summary>How a length is said: "4 bars", or "1 bar and 2 beats".</summary>
    /// <param name="bars">The length in bars.</param>
    /// <returns>The words.</returns>
    internal string SaidLength(double bars)
    {
        long length = LengthOf(bars), whole = length / BarMicros;
        double rest = (length % BarMicros) / (double)NotePipeline.Beat;
        string some = whole == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{whole} bar{(whole == 1 ? string.Empty : "s")}");
        string more = rest == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{rest:0.###} beat{(rest == 1 ? string.Empty : "s")}");
        return some.Length > 0 && more.Length > 0 ? some + " and " + more : some + more;
    }

    // all clips of a block now, or null when it is not on the screen or its placement is not written
    private List<PlaylistClip>? ClipsOf(string block)
    {
        PlaylistLine? line = layout.Lines.FirstOrDefault(l => l.Clips.Any(c => c.Block == block));
        List<PlaylistClip>? clips = line?.Clips.Where(c => c.Block == block).ToList();
        return clips is { Count: > 0 } && !clips.Any(c => c.Implicit) ? clips : null;
    }

    /// <summary>The number of the clip of a block that lies on some bars, or null.</summary>
    /// <param name="block">The block.</param>
    /// <param name="at">The first bar.</param>
    /// <param name="span">The length.</param>
    /// <returns>The number.</returns>
    internal int? PartAt(string block, double at, double span) =>
        layout.Lines.SelectMany(l => l.Clips).FirstOrDefault(c => c.Block == block && Math.Abs(c.Start - at) < 1e-6 && Math.Abs(c.Span - span) < 1e-6)?.Index;

    private ClipWish Wish(PlaylistClip clip) => new(clip.Index, SpotOf(clip.Start), LengthOf(clip.Span));

    // asks for the clips of a block as places in the song; false when whole bars will do, so that the caller asks for the placement of the header
    private bool Spots(string block, bool needed, Func<List<PlaylistClip>, IEnumerable<ClipWish>?> change, string done)
    {
        if (ClipsOf(block) is not { } clips || (!needed && !clips.Any(c => c.Fine))) return false;
        if (change(clips) is { } wishes) ClipsLayoutRequested?.Invoke(block, [.. wishes], done);
        return true;
    }

    internal void ChangeClip(string block, int index, double at, double length, double from)
    {
        // a start that is dragged leaves the notes where they are: the clip begins later in them
        bool fine = !Whole(at) || !Whole(length);
        long before = TextRevision();
        if (!Spots(block, fine, clips => clips.Select(c => c.Index != index ? Wish(c) : new ClipWish(index, SpotOf(at), LengthOf(length), Math.Max(0, LengthOf(from)))),
            $"{block} now plays from {SaidPlace(at)} for {SaidLength(length)}."))
        {
            PartChanged?.Invoke(block, index, (int)Math.Round(at), (int)Math.Round(length), from == 0);
        }

        if (TextRevision() != before) PutClip(block, index, at, length);
    }

    /// <summary>Gets or sets what counts the changes of the text: it tells whether an edit that was asked for was made or refused.</summary>
    internal Func<long> TextRevision { get; set; } = () => 0;

    // the clip stands where it was put as soon as the text says so: the song is read again a moment later, and until then the view would show the old place
    private void PutClip(string block, int index, double at, double length)
    {
        PlaylistClip Put(PlaylistClip c) => c.Block != block || c.Index != index ? c : c with
        {
            Start = at,
            Span = length,
            At = (int)Math.Floor(at + 1e-6),
            Length = Math.Max(1, (int)Math.Ceiling(at + length - 1e-6) - (int)Math.Floor(at + 1e-6)),
            Fine = c.Fine || !Whole(at) || !Whole(length),
        };
        foreach (PlaylistLine line in layout.Lines)
        {
            for (int i = 0; i < line.Clips.Count; i++) line.Clips[i] = Put(line.Clips[i]);
        }

        InvalidateVisual();
    }

    internal void RepeatClip(string block, int index, double at, double length)
    {
        bool fine = !Whole(at) || !Whole(length);
        if (Spots(block, fine, clips => [.. clips.Select(Wish), new ClipWish(index, SpotOf(at), LengthOf(length))], $"{block} plays again at {SaidPlace(at)}.")) return;
        ClipRepeatRequested?.Invoke(block, index, (int)Math.Round(at), (int)Math.Round(length));
    }

    internal void CutClip(string block, int index, double at)
    {
        bool again = pendingDoc is { } doc && doc.Blocks.FirstOrDefault(b => b.Name == block) is { } node && Edits.BeginsAgain(doc, node);
        if (Spots(block, !Whole(at) || again, clips =>
        {
            if (clips.FirstOrDefault(c => c.Index == index) is not { } clip || at <= clip.Start + 1e-6 || at >= clip.Start + clip.Span - 1e-6) return null;
            double first = at - clip.Start;
            return
            [
                .. clips.Where(c => c.Index != index).Select(Wish),
                new ClipWish(index, SpotOf(clip.Start), LengthOf(first)),
                new ClipWish(index, SpotOf(at), LengthOf(clip.Span - first), LengthOf(first)),
            ];
        }, $"Split clip {index + 1} of {block} at {SaidPlace(at)}. The second clip goes on where the first one stops.")) return;
        ClipSplitRequested?.Invoke(block, index, (int)Math.Round(at));
    }

    private void RemoveClip(string block, int index)
    {
        PlaylistClip? chosen = SelectedClip();
        long before = TextRevision();
        // the only clip goes the old way, which says why it cannot
        if (ClipsOf(block) is not { Count: > 1 } || !Spots(block, false, clips => clips.Where(c => c.Index != index).Select(Wish), $"Removed clip {index + 1} of {block}."))
        {
            PartRemoveRequested?.Invoke(block, index);
        }

        if (TextRevision() != before) Gone(chosen, block, [index]);
    }

    private void CopyClipAfter(string block, int index)
    {
        if (Spots(block, false, clips => clips.FirstOrDefault(c => c.Index == index) is { } clip
            ? [.. clips.Select(Wish), new ClipWish(index, SpotOf(clip.Start + clip.Span), LengthOf(clip.Span))] : null, $"{block} plays again after clip {index + 1}.")) return;
        ClipCopyRequested?.Invoke(block, index);
    }

    // the grid, in the menu of a line and of a clip
    private MenuItem GridItem()
    {
        MenuItem parent = new()
        {
            Header = "Grid",
            IsEnabled = FinePlaces,
            ToolTip = FinePlaces
            ? "Where a clip goes when it is dragged. Hold Alt for the finest step." : "Clips stand on whole bars here."
        };
        for (int i = 0; i < Grids.Length; i++)
        {
            int own = i;
            MenuItem item = Item(Grids[i].Name, string.Empty, true, () => GridIndex = own);
            item.IsChecked = grid == i;
            parent.Items.Add(item);
        }

        return parent;
    }
}
