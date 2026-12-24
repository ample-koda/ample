using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>Makes a control of a block learnable (<see cref="SongLearn.For"/>).</summary>
/// <param name="control">The control.</param>
/// <param name="name">What it writes: a parameter, or the path of an option in a section.</param>
/// <param name="show">Moves the control to a place (0 to 1) and its text while a MIDI control turns the value, without writing; null when the panel shows it after the write.</param>
/// <param name="own">How the control itself turns and writes, for one that is not written by its name; null: through the song.</param>
/// <returns>True when the control can be learned.</returns>
public delegate bool LearnHook(FrameworkElement control, string name, Action<double, string>? show = null, LearnValue? own = null);

/// <summary>
/// The one way from a value control of a song to MIDI Learn: the same menu, dot, tooltip and L for a slider, a fader, a switch and a drawn knob
/// (<see cref="KnobLearn"/>). The value is read and written by its name in the song, so it means the same with the panel open and closed.
/// </summary>
internal static class SongLearn
{
    private static readonly ConditionalWeakTable<SongDocument, SongKnobs> Songs = [];

    /// <summary>What makes the controls of a block learnable, or null without a song.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The hook.</returns>
    public static LearnHook? For(SongDocument? song, string? block) =>
        song is null || string.IsNullOrEmpty(block) ? null : (control, name, show, own) => Attach(control, song, new LearnTarget(block, name), show, own);

    /// <summary>Makes a control learnable.</summary>
    /// <param name="control">The control.</param>
    /// <param name="song">The song it writes.</param>
    /// <param name="target">What it writes.</param>
    /// <param name="show">Moves the control without writing, or null.</param>
    /// <param name="own">How it turns and writes by itself, or null.</param>
    /// <returns>False for a value that follows a curve or a control: there is nothing to turn.</returns>
    public static bool Attach(FrameworkElement control, SongDocument song, LearnTarget target, Action<double, string>? show = null, LearnValue? own = null)
    {
        SongKnobs knobs = Of(song);
        if (own is null && knobs.Place(target) is null) return false;
        if (control is Knob knob)
        {
            KnobLearn.Attach(knob, target);   // it turns and writes by itself
            return true;
        }

        Func<string?> refused = () => song.IsReadOnly ? StudioSession.LookOnlyRefusal : null;
        LearnValue value = own is not null ? own with { Refused = refused } : new LearnValue(
            () => knobs.Place(target) ?? 0,
            place =>
            {
                if (knobs.Turn(target, place)) show?.Invoke(place, knobs.Item(target) ?? string.Empty);
            },
            knobs.Land)
        {
            Refused = refused,
            IsSwitch = knobs.IsSwitch(target),
            Text = () => knobs.Text(target) ?? string.Empty,
            Range = knobs.Range(target),
        };
        KnobLearn.Attach(control, target, value);
        return true;
    }

    /// <summary>The knobs of a song: one for each song, so two views of one value are one turn and one step of Undo.</summary>
    /// <param name="song">The song.</param>
    /// <returns>The knobs.</returns>
    public static SongKnobs Of(SongDocument song) => Songs.GetValue(song, s => new SongKnobs(() => s));

    /// <summary>Whether a key belongs to MIDI Learn at the control that has the focus: L is not a shortcut of the window there. The mixer draws its controls itself.</summary>
    /// <param name="focused">What has the focus.</param>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">What is held with it.</param>
    /// <returns>True when the control takes it.</returns>
    public static bool Owns(object? focused, Key key, ModifierKeys modifiers) =>
        KnobLearn.OwnsKey(focused, key, modifiers) || (focused is MixerView { ChosenPart: not null } && KnobLearn.IsLearnKey(key, modifiers));
}
