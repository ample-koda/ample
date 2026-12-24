using System.Globalization;
using System.Windows.Controls;
using System.Windows.Input;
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
        switch (d.Mode)
        {
            case DragMode.Move:
                return (Math.Clamp(Free(d.OrigAt + moved), 1, Math.Max(1, Math.Max(last, end) - d.OrigLength)), d.OrigLength);
            case DragMode.Start:
                double start = Math.Clamp(Free(d.OrigAt + moved), 1, end - least);
                return (start, Tidy(end - start));
            default:
                return (d.OrigAt, Tidy(Math.Clamp(Free(end + moved), d.OrigAt + least, Math.Max(last, end)) - d.OrigAt));
        }
    }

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

    private ClipWish Wish(PlaylistClip clip) => new(clip.Index, SpotOf(clip.Start), LengthOf(clip.Span));

    // asks for the clips of a block as places in the song; false when whole bars will do, so that the caller asks for the placement of the header
    private bool Spots(string block, bool needed, Func<List<PlaylistClip>, IEnumerable<ClipWish>?> change, string done)
    {
        if (ClipsOf(block) is not { } clips || (!needed && !clips.Any(c => c.Fine))) return false;
        if (change(clips) is { } wishes) ClipsLayoutRequested?.Invoke(block, [.. wishes], done);
        return true;
    }

    private void ChangeClip(string block, int index, double at, double length, double from)
    {
        // a start that is dragged leaves the notes where they are: the clip begins later in them
        bool fine = !Whole(at) || !Whole(length);
        if (Spots(block, fine, clips => clips.Select(c => c.Index != index ? Wish(c) : new ClipWish(index, SpotOf(at), LengthOf(length), Math.Max(0, LengthOf(from)))),
            $"{block} now plays from {SaidPlace(at)} for {SaidLength(length)}.")) return;
        PartChanged?.Invoke(block, index, (int)Math.Round(at), (int)Math.Round(length));
    }

    private void RepeatClip(string block, int index, double at, double length)
    {
        bool fine = !Whole(at) || !Whole(length);
        if (Spots(block, fine, clips => [.. clips.Select(Wish), new ClipWish(index, SpotOf(at), LengthOf(length))], $"{block} plays again at {SaidPlace(at)}.")) return;
        ClipRepeatRequested?.Invoke(block, index, (int)Math.Round(at), (int)Math.Round(length));
    }

    private void CutClip(string block, int index, double at)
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
        // the only clip goes the old way, which says why it cannot
        if (ClipsOf(block) is { Count: > 1 } && Spots(block, false, clips => clips.Where(c => c.Index != index).Select(Wish), $"Removed clip {index + 1} of {block}.")) return;
        PartRemoveRequested?.Invoke(block, index);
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
            MenuItem item = Item(Grids[i].Name, string.Empty, true, () => grid = own);
            item.IsChecked = grid == i;
            parent.Items.Add(item);
        }

        return parent;
    }
}
