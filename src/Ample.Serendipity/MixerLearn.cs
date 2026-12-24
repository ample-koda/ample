using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>A drawn control of the mixer: what it writes and where it is.</summary>
/// <param name="Block">The mixer or bus.</param>
/// <param name="Name">What it writes: "gain 2", "fader".</param>
/// <param name="Place">Where it is drawn.</param>
public sealed record MixerPart(string Block, string Name, Rect Place);

/// <summary>
/// MIDI Learn in the mixer. The strips are drawn, so every fader, pan, mute and solo in view has an unseen element over it that carries the menu, the dot and the
/// message of <see cref="KnobLearn"/>. It takes no click itself: the mixer hands it the pick, the key and Shift with a right click, and has the lines of MIDI Learn in its own menu.
/// </summary>
public sealed class MixerLearn : Canvas
{
    private readonly MixerView mixer;
    private readonly SongDocument song;
    private readonly Dictionary<string, (Border On, MixerPart Part)> spots = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="MixerLearn"/> class.</summary>
    /// <param name="mixer">The mixer it lies over.</param>
    /// <param name="song">The song the mixer writes.</param>
    public MixerLearn(MixerView mixer, SongDocument song)
    {
        this.mixer = mixer ?? throw new ArgumentNullException(nameof(mixer));
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        IsHitTestVisible = false;
        ClipToBounds = true;
        mixer.ColumnsChanged += Place;
        mixer.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (KnobLearn.Picking && PartAt(e.GetPosition(mixer)) is { } part) (e.Handled, _) = (true, Learn(part));
        };
        mixer.MouseRightButtonUp += (_, e) => e.Handled |= Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && Ask(e.GetPosition(mixer));
        mixer.MenuExtras = Into;
        mixer.KeyDown += (_, e) =>
        {
            if (e.Handled || !KnobLearn.IsLearnKey(e.Key, Keyboard.Modifiers) || mixer.ChosenPart is not { } chosen) return;
            KnobLearn.Ask(TargetOf(chosen));
            e.Handled = true;
        };
    }

    /// <summary>Gets what can be learned and is in view.</summary>
    internal IReadOnlyList<MixerPart> Shown => [.. spots.Values.Select(s => s.Part)];

    /// <summary>Puts the elements over the parts that are in view.</summary>
    internal void Place()
    {
        IReadOnlyList<MixerPart> parts = mixer.Parts;
        HashSet<string> used = [.. parts.Select(p => TargetOf(p).Key)];
        foreach (string gone in spots.Keys.Where(k => !used.Contains(k)).ToList())
        {
            Children.Remove(spots[gone].On);
            spots.Remove(gone);
        }

        foreach (MixerPart part in parts)
        {
            LearnTarget target = TargetOf(part);
            if (!spots.TryGetValue(target.Key, out (Border On, MixerPart Part) spot))
            {
                Border on = new();
                if (!SongLearn.Attach(on, song, target, (_, text) => mixer.ShowTurned(part.Block, part.Name, text))) continue;   // a curve moves it
                spot = (on, part);
                Children.Add(on);
            }

            spots[target.Key] = (spot.On, part);
            (spot.On.Width, spot.On.Height) = (part.Place.Width, part.Place.Height);
            SetLeft(spot.On, part.Place.X);
            SetTop(spot.On, part.Place.Y);
        }
    }

    /// <summary>Shift and a right click on the mixer: the control under it is learned at once.</summary>
    /// <param name="at">The place.</param>
    /// <returns>True when a control took it.</returns>
    internal bool Ask(Point at)
    {
        if (PartAt(at) is not { } part) return false;
        KnobLearn.Ask(TargetOf(part));
        return true;
    }

    /// <summary>Puts MIDI Learn into the menu of a control of the mixer, after its own lines.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="block">The mixer or bus.</param>
    /// <param name="name">What it writes.</param>
    internal void Into(ContextMenu menu, string block, string name)
    {
        LearnTarget target = new(block, name);
        if (spots.ContainsKey(target.Key)) LearnMenu.Into(menu, () => target);   // no spot: a curve moves it
    }

    private static LearnTarget TargetOf(MixerPart part) => new(part.Block, part.Name);

    private static bool Learn(MixerPart part)
    {
        KnobLearn.Learn(TargetOf(part));
        return true;
    }

    private MixerPart? PartAt(Point at) => spots.Values.Select(s => s.Part).FirstOrDefault(p => p.Place.Contains(at));
}
