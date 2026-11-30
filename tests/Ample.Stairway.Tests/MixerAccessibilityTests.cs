using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>The mixer for a screen reader and UI Automation (plan/native-studio-gaps.md E7): a real slider and toggle per strip that go through the same path as the drawn mixer.</summary>
public sealed class MixerAccessibilityTests
{
    private const string Song = """
        composition "t" { ample 1  tempo 100  master-seed 5 }

        sequencer sq at 1 for 4 {
          lanes lane1=bass lane2=lead
          sequence {
            sequencer 1
            channel bass bass vol=-6
            channel lead notes wave=triangle vol=-10
            pattern verse bars=2
              bass 1:0:1:45:100
              lead 1:0:1:69:96
            playlist
              clip verse track=1 at=1 for=2
          }
        }

        mixer mix {
          from sq.lane1 -> audio1
          from sq.lane2 -> audio2
        }

        master master {
          from mix.audio -> audio
        }
        """;

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    private static MixerView Shown()
    {
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        MixerView mixer = new();
        mixer.Show(Parser.Parse(Song, spec));
        return mixer;
    }

    [Fact]
    public void Every_strip_has_a_gain_and_a_pan_slider_and_a_mute_and_a_solo_toggle_with_a_name_a_screen_reader_can_say() => OnSta(() =>
    {
        MixerView mixer = Shown();
        MixerAccessibility access = new(mixer);
        Assert.Equal(2, mixer.StripStates.Count);
        string[] names = [.. access.Children.OfType<StackPanel>().SelectMany(g => g.Children.OfType<System.Windows.FrameworkElement>()).Select(System.Windows.Automation.AutomationProperties.GetName)];
        Assert.Equal(["sq mix · 1 gain", "sq mix · 1 pan", "sq mix · 1 mute", "sq mix · 1 solo", "sq mix · 2 gain", "sq mix · 2 pan", "sq mix · 2 mute", "sq mix · 2 solo"], names);
        Assert.False(access.IsHitTestVisible);   // it is only for the automation tree: no clicks reach it
    });

    [Fact]
    public void A_change_of_a_slider_or_toggle_is_written_back_to_the_song_like_a_change_with_the_mouse() => OnSta(() =>
    {
        MixerView mixer = Shown();
        MixerAccessibility access = new(mixer);
        List<(string Block, string Name, string Value)> raised = [];
        mixer.ParameterChanged += (block, name, value) => raised.Add((block, name, value));
        StackPanel second = (StackPanel)access.Children[1];
        second.Children.OfType<Slider>().First(s => (string)s.Tag == "gain").Value = -6;
        second.Children.OfType<Slider>().First(s => (string)s.Tag == "pan").Value = -16;
        second.Children.OfType<ToggleButton>().First(t => (string)t.Tag == "mute").IsChecked = true;
        Assert.Equal(["gains", "pan", "mutes"], raised.Select(r => r.Name));
        Assert.All(raised, r => Assert.Equal("mix", r.Block));
        Assert.Contains("-6", raised[0].Value, StringComparison.Ordinal);
        Assert.Equal((-6, -16, true), (mixer.StripStates[1].Gain, mixer.StripStates[1].Pan, mixer.StripStates[1].Mute));
        Assert.Equal(0, mixer.StripStates[0].Gain);   // the first strip did not change
    });

    [Fact]
    public void A_change_on_the_drawn_mixer_moves_the_sliders_and_the_structure_is_kept_so_a_screen_reader_keeps_its_place() => OnSta(() =>
    {
        MixerView mixer = Shown();
        MixerAccessibility access = new(mixer);
        System.Windows.UIElement firstGroup = access.Children[0];
        mixer.SetStripValue(0, "gain", -12);   // what a drag of the fader ends with
        Slider gain = ((StackPanel)access.Children[0]).Children.OfType<Slider>().First(s => (string)s.Tag == "gain");
        Assert.Equal(-12, gain.Value);
        Assert.Same(firstGroup, access.Children[0]);   // not rebuilt
        mixer.SetStripValue(0, "gain", 999);   // held between -60 and 12
        Assert.Equal(12, mixer.StripStates[0].Gain);
        mixer.SetStripValue(99, "gain", 0);   // a strip that is not there: nothing happens
        mixer.SetStripValue(0, "nonsense", 1);
        Assert.Equal(12, mixer.StripStates[0].Gain);
    });

    [Fact]
    public void The_pan_knob_turns_from_left_stop_to_right_stop_and_a_dragged_control_names_its_value()
    {
        Assert.Equal(0, MixerView.KnobAngle(0));
        Assert.Equal(135, MixerView.KnobAngle(32));
        Assert.Equal(-135, MixerView.KnobAngle(-99));
        Assert.Equal("C", MixerView.DragText(false, 0));
        Assert.Equal("L12", MixerView.DragText(false, -12));
        Assert.Equal("+3 dB", MixerView.DragText(true, 3));
        Assert.Equal("-6 dB", MixerView.DragText(true, -6));
    }

    [Fact]
    public void The_wheel_turns_a_knob_and_a_lane_of_a_bus_comes_back_to_the_centre()
    {
        // review 2026-11-26: a bus lane moved by 16 and snapped, so from the right (32 - 16 = 16) it snapped back to the right and never reached the centre
        Assert.Equal(2, MixerView.WheelPan(0, 120, snap: false, fine: false));
        Assert.Equal(-1, MixerView.WheelPan(0, -120, snap: false, fine: true));
        Assert.Equal(32, MixerView.WheelPan(31, 120, snap: false, fine: false));   // held at the stop
        Assert.Equal(32, MixerView.WheelPan(0, 120, snap: true, fine: false));
        Assert.Equal(0, MixerView.WheelPan(32, -120, snap: true, fine: false));
        Assert.Equal(-32, MixerView.WheelPan(0, -120, snap: true, fine: true));   // Shift changes nothing on a bus
        Assert.Equal(0, MixerView.WheelPan(-32, 120, snap: true, fine: false));
        Assert.Equal(32, MixerView.WheelPan(32, 120, snap: true, fine: false));
    }

    [Fact]
    public void The_value_label_of_a_drag_is_drawn_over_every_strip() => OnSta(() =>
    {
        // review 2026-11-26: the label (E6) was drawn with its own strip, so the strips after it covered the part that reaches right of the pointer
        MixerView mixer = Shown();
        mixer.Measure(new System.Windows.Size(900, 420));
        mixer.Arrange(new System.Windows.Rect(0, 0, 900, 420));
        mixer.ShowForPicture();   // a pan drag on the first lane, with its label
        Assert.Equal("L12", mixer.DragValueText);
        System.Windows.Media.DrawingGroup drawing = new();
        using (System.Windows.Media.DrawingContext dc = drawing.Open())
        {
            System.Reflection.MethodInfo render = typeof(MixerView).GetMethod("OnRender", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            render.Invoke(mixer, [dc]);
        }

        List<System.Windows.Media.Drawing> flat = [];
        Flatten(drawing, flat);
        // the label's box is the only rounded rectangle of the mixer; after it only its text may come, never a strip's background
        int label = flat.FindLastIndex(d => d is System.Windows.Media.GeometryDrawing { Geometry: System.Windows.Media.RectangleGeometry { RadiusX: 3 } });
        Assert.True(label >= 0, "the value label was drawn");
        Assert.True(flat.Count > label + 1, "the label has its text");
        Assert.All(flat.Skip(label + 1), d => Assert.IsType<System.Windows.Media.GlyphRunDrawing>(d));
    });

    private static void Flatten(System.Windows.Media.Drawing drawing, List<System.Windows.Media.Drawing> into)
    {
        if (drawing is System.Windows.Media.DrawingGroup group)
        {
            foreach (System.Windows.Media.Drawing child in group.Children) Flatten(child, into);
        }
        else
        {
            into.Add(drawing);
        }
    }
}
