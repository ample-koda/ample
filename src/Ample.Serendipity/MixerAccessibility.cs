using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Serendipity;

/// <summary>What a strip of the mixer holds, for the accessible copy of the mixer.</summary>
/// <param name="Name">The name a screen reader says: the source, the mixer or bus and the lane.</param>
/// <param name="Gain">The level in dB.</param>
/// <param name="Pan">The pan from -32 to 32 (a bus snaps to left, centre, right).</param>
/// <param name="Mute">Whether it is muted.</param>
/// <param name="Solo">Whether it is soloed.</param>
/// <param name="CanPan">Whether the strip has a pan control (a bus strip has none).</param>
public sealed record MixerStripState(string Name, double Gain, int Pan, bool Mute, bool Solo, bool CanPan);

/// <summary>
/// The mixer for a screen reader and for UI Automation (plan/native-studio-gaps.md E7): the mixer is drawn, so it has no controls of its own. This panel holds a real slider for the gain and
/// the pan of every strip and a real toggle for mute and solo. It is not seen (no opacity, no clicks) but it is in the automation tree, it follows what the mouse and the keyboard
/// change on the drawn mixer, and a change made here goes through the same path as a change made there. It is only rebuilt when the strips are other strips, so a screen reader keeps its place.
/// </summary>
public sealed class MixerAccessibility : StackPanel
{
    private readonly MixerView mixer;
    private string structure = string.Empty;
    private bool syncing;

    /// <summary>Makes the accessible copy of a mixer.</summary>
    /// <param name="mixer">The drawn mixer.</param>
    public MixerAccessibility(MixerView mixer)
    {
        this.mixer = mixer ?? throw new ArgumentNullException(nameof(mixer));
        Opacity = 0;
        IsHitTestVisible = false;
        Width = 1;
        Height = 1;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetName(this, "Mixer controls");
        mixer.StripsChanged += Sync;
        Sync();
    }

    private void Sync()
    {
        IReadOnlyList<MixerStripState> states = mixer.StripStates;
        IReadOnlyList<MixerFaderState> faders = mixer.FaderStates;
        string now = string.Join('|', states.Select(s => s.Name + ":" + s.CanPan)) + "#" + string.Join('|', faders.Select(f => f.Name));
        syncing = true;
        try
        {
            if (now != structure)
            {
                structure = now;
                Children.Clear();
                for (int i = 0; i < states.Count; i++) Children.Add(Group(i, states[i]));
                for (int i = 0; i < faders.Count; i++) Children.Add(FaderGroup(i, faders[i]));
            }

            for (int i = 0; i < faders.Count && states.Count + i < Children.Count; i++)
            {
                if (Children[states.Count + i] is StackPanel { Children: [Slider knob] })
                {
                    knob.Value = faders[i].Knob / 100.0;
                    knob.IsEnabled = faders[i].Moving is null;   // a curve or a control moves it
                    AutomationProperties.SetHelpText(knob, faders[i].Tip);
                }
            }

            for (int i = 0; i < states.Count && i < Children.Count; i++)
            {
                if (Children[i] is not StackPanel group) continue;
                MixerStripState state = states[i];
                foreach (UIElement child in group.Children)
                {
                    switch (child)
                    {
                        case Slider { Tag: "gain" } gain: gain.Value = state.Gain; break;
                        case Slider { Tag: "pan" } pan: pan.Value = state.Pan; break;
                        case ToggleButton { Tag: "mute" } mute: mute.IsChecked = state.Mute; break;
                        case ToggleButton { Tag: "solo" } solo: solo.IsChecked = state.Solo; break;
                    }
                }
            }
        }
        finally
        {
            syncing = false;
        }
    }

    private StackPanel Group(int index, MixerStripState state)
    {
        StackPanel group = new();
        AutomationProperties.SetName(group, state.Name);
        group.Children.Add(Range(index, state.Name + " gain", "gain", MixerView.MinGain, MixerView.MaxGain, 1, 6));
        if (state.CanPan) group.Children.Add(Range(index, state.Name + " pan", "pan", -32, 32, 1, 8));
        group.Children.Add(Toggle(index, state.Name + " mute", "mute"));
        group.Children.Add(Toggle(index, state.Name + " solo", "solo"));
        return group;
    }

    private StackPanel FaderGroup(int index, MixerFaderState state)
    {
        StackPanel group = new();
        AutomationProperties.SetName(group, state.Name);
        Slider knob = new() { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 10, Tag = "fader", Width = 40 };
        AutomationProperties.SetName(knob, state.Name);
        knob.ValueChanged += (_, e) =>
        {
            if (!syncing) mixer.SetFaderValue(index, (int)Math.Round(e.NewValue * 100));
        };
        group.Children.Add(knob);
        return group;
    }

    private Slider Range(int index, string name, string what, int minimum, int maximum, int small, int large)
    {
        Slider slider = new() { Minimum = minimum, Maximum = maximum, SmallChange = small, LargeChange = large, IsSnapToTickEnabled = true, TickFrequency = 1, Tag = what, Width = 40 };
        AutomationProperties.SetName(slider, name);
        slider.ValueChanged += (_, e) =>
        {
            if (!syncing) mixer.SetStripValue(index, what, (int)Math.Round(e.NewValue));
        };
        return slider;
    }

    private ToggleButton Toggle(int index, string name, string what)
    {
        ToggleButton toggle = new() { Content = what == "mute" ? "M" : "S", Tag = what, Width = 20 };
        AutomationProperties.SetName(toggle, name);
        RoutedEventHandler changed = (_, _) =>
        {
            if (!syncing) mixer.SetStripValue(index, what, toggle.IsChecked == true ? 1 : 0);
        };
        toggle.Checked += changed;
        toggle.Unchecked += changed;
        return toggle;
    }
}
