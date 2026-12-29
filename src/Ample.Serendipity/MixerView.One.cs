using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>One mixer of the song at a time: which one is in view, and the key on a strip that opens the mixer behind it. <see cref="MixerChoice"/> is the row above the strips.</summary>
public sealed partial class MixerView
{
    private const double OpenWidth = 18;

    private bool all = true;   // every mixer beside each other
    private string? asked;     // the mixer that was opened; null: the last one of the song
    private List<string> names = [];   // the mixers in the order of the song
    private string? next;      // a mixer of a block that was chosen before the strips of its song were read

    /// <summary>Raised when the song has other mixers, or when another one is in view.</summary>
    internal event Action? MixersChanged;

    /// <summary>Gets the mixers of the song.</summary>
    internal MixerTree Mixers { get; private set; } = MixerTree.None;

    /// <summary>Gets whether there is something to choose: a song with one mixer has nothing.</summary>
    internal bool HasChoice => Mixers.All.Count > 1;

    /// <summary>Gets the mixer in view, or null when all of them are.</summary>
    internal string? OpenedMixer => all || !HasChoice ? null : asked ?? Mixers.Main;

    /// <summary>Gets the height of the row with the choice, 0 when it is not there.</summary>
    internal double ChoiceHeight => HasChoice ? StudioSizes.MixerChoice : 0;

    /// <summary>Shows the last mixer of the song, also of a song that comes later.</summary>
    internal void OpenMain()
    {
        all = false;
        asked = next = null;
        ShowOther();
    }

    /// <summary>Shows the strips of one mixer, or of every mixer beside each other.</summary>
    /// <param name="name">The mixer or bus; null for all of them.</param>
    internal void OpenMixer(string? name)
    {
        all = name is null;
        next = null;
        if (name is not null) asked = name;
        ShowOther();
    }

    /// <summary>Goes with the block that was chosen; while every mixer is in view there is nowhere to go.</summary>
    /// <param name="name">The mixer it goes into.</param>
    internal void FollowTo(string name)
    {
        if (all) return;
        if (every.Count > 0 && !names.Contains(name)) next = name;   // the board shows a new block before the strips are read: they open it then
        else if (name != OpenedMixer) OpenMixer(name);
        else next = null;
    }

    private void ShowOther()
    {
        if (drag != Drag.None) CancelDrag();
        FlushWheel();
        (chosen, keep) = (-1, null);
        scrollX = 0;
        laneLevels.Clear();
        if (every.Count > 0) ShowStrips();
    }

    // which mixers the song has now; one that got another name stays in view
    private void ReadMixers()
    {
        List<string> now = [.. every.Where(s => s.Kind != StripKind.Master).Select(s => s.Block).Distinct(StringComparer.Ordinal)];
        if (asked is { } was && !now.Contains(was))
        {
            int at = names.IndexOf(was);
            asked = at >= 0 && now.Count == names.Count && !names.Contains(now[at]) ? now[at] : null;
        }

        if (next is { } soon && now.Contains(soon)) (asked, next) = (soon, null);
        names = now;
        Mixers = new MixerTree(now, every.Where(s => s.Kind == StripKind.Lane && s.Index >= 0).Select(s => (s.Block, s.Title)), masterMix);
    }

    private void ShowStrips()
    {
        string? one = OpenedMixer;
        Strip? was = chosen >= 0 && chosen < strips.Count ? strips[chosen] : null;   // the strips can fold: the chosen one stays chosen at its new place
        if (was is not null) keep = every.Find(s => IsSameStrip(s, was));
        strips.Clear();
        strips.AddRange(Folded([.. every.Where(s => one is null || s.Kind == StripKind.Master || s.Block == one)]));
        if (was is not null) (chosen, keep) = strips.FindIndex(s => IsSameStrip(s, was)) is >= 0 and var at ? (at, strips[at]) : (-1, null);
        stripsStamp++;
        ClampScroll();
        InvalidateVisual();
        StripsChanged?.Invoke();
        MixersChanged?.Invoke();
    }

    // the mixer behind an input, when it is not in view itself
    private string? Opens(Strip s) => OpenedMixer is { } one && s.Kind == StripKind.Lane && s.Title != one && names.Contains(s.Title) ? s.Title : null;

    /// <summary>Gets the keys in view that open a mixer: the mixer and the place (a test).</summary>
    internal IReadOnlyList<(string Mixer, Rect Place)> Doors =>
        [.. strips.Select((s, i) => (Mixer: Opens(s), Left: StripLeft(i))).Where(d => d.Mixer is not null).Select(d => (d.Mixer!, OpenRect(d.Left)))];

    private static Rect OpenRect(double left) => new(left + StripWidth - OpenWidth, 1, OpenWidth - 1, 18);

    // a small arrow to the right at the end of the name, with a line before it
    private static void DrawOpen(DrawingContext dc, double left, Brush ink)
    {
        Rect place = OpenRect(left);
        double x = Math.Round(place.Left + (place.Width / 2)) - 1.5, y = place.Top + (place.Height / 2);
        dc.PushOpacity(0.4);
        dc.DrawRectangle(ink, null, new Rect(place.Left, place.Top + 3, 1, place.Height - 6));
        dc.Pop();
        PathFigure arrow = new(new Point(x, y - 4), [new LineSegment(new Point(x + 4, y), true), new LineSegment(new Point(x, y + 4), true)], false);
        dc.DrawGeometry(null, new Pen(ink, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, new PathGeometry([arrow]));
    }
}
