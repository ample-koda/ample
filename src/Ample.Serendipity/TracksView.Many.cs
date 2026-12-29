using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Several clips at once: a frame that is drawn around them picks them, and then they move, copy, double and go together.</summary>
internal sealed partial class TracksView
{
    private readonly HashSet<(string Block, int Index, bool Sequence)> picks = [];
    private bool framing;   // the frame with every tool
    private Rect? frame;
    private Point? frameTo;
    private IReadOnlyList<ClipGoes> going = [];
    private bool goingCopy;

    /// <summary>A clip is to be heard on its own.</summary>
    internal event Action<TrackClip>? ClipHeard;

    /// <summary>Plays the sound of a clip on its own (Alt and the right button).</summary>
    /// <param name="clip">The clip.</param>
    internal void HearClip(TrackClip clip)
    {
        if (clip.Curve is null) ClipHeard?.Invoke(clip);
    }

    /// <summary>Gets the clips that are picked together; one clip that is chosen counts too.</summary>
    internal IReadOnlyList<TrackClip> Picked => [.. clips.Where(c => picks.Count > 0 ? picks.Contains(c.Key) : c.Key == chosen)];

    private bool Busy => drag is not null || sweep is not null || frame is not null;

    /// <summary>Picks every clip.</summary>
    internal void PickAll() => Pick(clips);

    private void Pick(IEnumerable<TrackClip> them)
    {
        picks.Clear();
        picks.UnionWith(them.Select(c => c.Key));
        chosen = clips.FirstOrDefault(c => picks.Contains(c.Key))?.Key;
        if (picks.Count > 1) host.Say($"{picks.Count} clips chosen.");
        InvalidateVisual();
    }

    /// <summary>Takes a clip into the choice, or out of it.</summary>
    /// <param name="clip">The clip.</param>
    internal void TogglePick(TrackClip clip)
    {
        List<TrackClip> now = [.. Picked];
        if (!now.Remove(clip)) now.Add(clip);
        Pick(now);
    }

    /// <summary>Lets go of every clip.</summary>
    internal void Unpick()
    {
        chosen = null;
        picks.Clear();
        InvalidateVisual();
    }

    private void KeepPicks() => picks.IntersectWith(clips.Select(c => c.Key));

    // where the clips go when they move by some bars and tracks; as far as the first of them that meets an edge or a clip that stays
    private List<ClipGoes> GoesBy(double bars, int tracks, bool copy)
    {
        IReadOnlyList<TrackClip> them = Picked;
        double low = them.Where(c => !c.Whole).Select(c => FirstBar(c) - c.At).DefaultIfEmpty(0).Max();
        double high = them.Where(c => !c.Whole).Select(c => TimelineEdits.MaxBar + 1 - c.End).DefaultIfEmpty(0).Min();
        bars = low > high ? 0 : Math.Clamp(bars, low, high);
        tracks = Math.Clamp(tracks, 1 - them.Min(c => c.Track), ViewTracks.Last - them.Max(c => c.Track));
        HashSet<(string, int, bool)> keys = [.. them.Select(c => c.Key)];
        // a sound cannot play two clips at once: the group stays where it was when it would lie on another clip of the same sound
        bool Free(double by) => them.Where(c => c is { Whole: false, Pattern: null, Drum: null }).All(c => clips.All(o =>
            o.Key.Block != c.Key.Block || (!copy && keys.Contains(o.Key)) || o.End <= c.At + by + 1e-6 || o.At >= c.End + by - 1e-6));
        double step = them.Max(StepOf);
        while (bars != 0 && !Free(bars)) bars = Math.Abs(bars) <= step + 1e-9 ? 0 : OnStep(bars - (Math.Sign(bars) * step), step);
        return [.. them.Select(c => new ClipGoes(c, c.Whole ? c.At : c.At + bars, c.Track + tracks))];
    }

    private void DragMany(Drag d, Point p, bool copy)
    {
        goingCopy = copy;
        going = GoesBy(OnStep(BarAt(p.X) - d.From, Picked.Max(StepOf)), Math.Clamp(TrackAt(p.Y), 1, ViewTracks.Last) - d.Clip.Track, copy);
        InvalidateVisual();
    }

    private TrackClip Going(TrackClip clip) =>
        !goingCopy && going.FirstOrDefault(g => g.Clip.Key == clip.Key) is { } goes ? clip with { At = goes.At, Track = goes.Track } : clip;

    // the end of a frame or of a drag of several clips
    private bool ReleaseMany()
    {
        if (frame is { } from)
        {
            Rect box = new(from.TopLeft, frameTo ?? from.TopLeft);
            (frame, frameTo) = (null, null);
            if (box is { Width: < 4, Height: < 4 }) Unpick();
            else Pick(clips.Where(c => Box(c.Track, c.At, c.Span).IntersectsWith(box)));
            return true;
        }

        if (picks.Count < 2 || drag is not { Part: Part.Middle } d) return false;
        (IReadOnlyList<ClipGoes> to, bool copy) = (going, goingCopy);
        (drag, going) = (null, []);
        if (to.Count == 0)
        {
            picks.Clear();   // a click on one of them chooses that one
            chosen = d.Clip.Key;
            InvalidateVisual();
        }
        else Send(to, copy);
        return true;
    }

    private void Send(IReadOnlyList<ClipGoes> to, bool copy)
    {
        bool still = to.All(g => TrackModel.Same(g.At, g.Clip.At));
        if (still && (copy || to.All(g => g.Track == g.Clip.Track)))
        {
            if (copy) host.Say("The copy lies on the same bars: put it on other bars.");
            InvalidateVisual();
            return;
        }

        if (host.MoveMany(to, copy) && !copy)
        {
            Dictionary<(string, int, bool), ClipGoes> moved = to.ToDictionary(g => g.Clip.Key);
            clips = [.. clips.Select(c => moved.TryGetValue(c.Key, out ClipGoes? g) ? c with { At = g.At, Track = g.Track } : c)];
        }

        InvalidateVisual();
    }

    /// <summary>A key for the clips that are chosen together.</summary>
    /// <param name="command">The command of the key, or null.</param>
    /// <param name="key">The key.</param>
    /// <returns>Whether it did something.</returns>
    internal bool ManyKey(string? command, Key key)
    {
        if (command == "pl-select-all")
        {
            PickAll();
            return true;
        }

        if (command == "pl-view-selection") return FitPicked();
        if (picks.Count < 2) return false;
        if (command == "pl-duplicate" && !host.Locked)
        {
            List<TrackClip> them = [.. Picked.Where(c => !c.Whole)];
            if (them.Count == 0) return true;
            double by = Math.Ceiling(them.Max(c => c.End) - 1e-6) - Math.Floor(them.Min(c => c.At) + 1e-6);
            List<ClipGoes> to = [.. GoesBy(by, 0, copy: true).Where(g => !g.Clip.Whole)];
            if (TrackModel.Same(to[0].At - to[0].Clip.At, by)) Send(to, copy: true);
            else host.Say("There is no room behind the clips.");
            return true;
        }

        if (command is not null || Keyboard.Modifiers != ModifierKeys.None) return false;
        if (key is Key.Delete && !host.Locked) host.Remove(Picked);
        else if (key is Key.Left or Key.Right && !host.Locked) Send(GoesBy(key == Key.Left ? -1 : 1, 0, copy: false), copy: false);
        else if (key is Key.Up or Key.Down && !host.Locked) Send(GoesBy(0, key == Key.Up ? -1 : 1, copy: false), copy: false);
        else return false;
        return true;
    }

    // the bars of the clips that are chosen fill the view
    private bool FitPicked()
    {
        double room = ActualWidth - Names;
        if (Picked is not { Count: > 0 } them || room < 100) return false;
        double from = axis.Measures(them.Min(c => c.At) - 1), to = axis.Measures(them.Max(c => c.End) - 1);
        barWidth = Math.Clamp((room - 12) / Math.Max(0.25, to - from), ArrangementZoom.MinBarWidth, 60);
        scrollBars = from;
        Clamp();
        InvalidateVisual();
        return true;
    }

    private void DrawMany(DrawingContext dc)
    {
        if (goingCopy) foreach (ClipGoes g in going) dc.DrawRoundedRectangle(GhostFill, GhostPen, Box(g.Track, g.At, g.Clip.Span), 3, 3);
        if (frame is { } from && frameTo is { } to) dc.DrawRectangle(GhostFill, GhostPen, new Rect(from.TopLeft, to));
    }
}
