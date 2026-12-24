using System.Windows;
using System.Windows.Input;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A mixer level above the end of the fader scale (+12 dB, up to +48 dB which the language allows): the strip shows what the song has, and a step, a drag or a
/// wheel turn starts from that level and never drops it to +12 unasked. Every rule here has the way it fails in a comment: switch the rule off and the test goes red.
/// </summary>
public sealed class MixerAboveScaleTests
{
    private const string Song = """
        composition "t" { ample 1  tempo 100  master-seed 5 }

        midi-clip c at 1 for 2 {
          notes "1:0:1:60:100"
        }

        synth a {
          from c.notes -> notes
        }

        synth b {
          from c.notes -> notes
        }

        mixer mix {
          inputs 2
          gains "21 -6"
          from a.audio -> audio1
          from b.audio -> audio2
        }

        master master {
          from mix.audio -> audio
        }
        """;

    private const double Height = 400;
    private const double FirstFaderX = 4 + 22;   // the gap of the view, then the middle of the fader of the first strip

    private static readonly SpecData Spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    private static (MixerView Mixer, List<(string Block, string Name, string Value)> Raised) Shown(string gains)
    {
        MixerView mixer = new() { Width = 800, Height = Height };
        mixer.Measure(new Size(800, Height));
        mixer.Arrange(new Rect(0, 0, 800, Height));
        mixer.Show(Parser.Parse(Song.Replace("\"21 -6\"", gains, StringComparison.Ordinal), Spec));
        mixer.UpdateLayout();
        List<(string, string, string)> raised = [];
        mixer.ParameterChanged += (block, name, value) => raised.Add((block, name, value));
        return (mixer, raised);
    }

    [Fact]
    public void A_strip_shows_the_level_of_the_song_above_12_dB_and_the_language_limit_cuts_the_rest()
    {
        // fails when the reader still cuts at 12: the first strip would say 12
        OnSta(() =>
        {
            (MixerView mixer, _) = Shown("\"21 48.1\"");
            Assert.Equal([21, 48], [.. mixer.StripStates.Where(s => s.CanPan).Select(s => s.Gain)]);
        });
    }

    [Fact]
    public void A_key_step_starts_from_the_real_level_and_is_one_write()
    {
        // fails when the step starts from the fader (12): Down would write 11 and Up 13
        OnSta(() =>
        {
            (MixerView mixer, List<(string Block, string Name, string Value)> raised) = Shown("\"21 -6\"");
            Assert.True(mixer.Press(new Point(FirstFaderX, new MixerStripPlan(Height).FaderTop), 1));   // chooses the strip; the press on the cap moves nothing
            mixer.CancelDrag();
            raised.Clear();
            Assert.True(mixer.KeyboardControl(Key.Down, ModifierKeys.None));
            Assert.Equal(20, mixer.StripStates[0].Gain);
            Assert.Single(raised);
            Assert.Contains("20", raised[0].Value, StringComparison.Ordinal);
            Assert.True(mixer.KeyboardControl(Key.Up, ModifierKeys.Shift));
            Assert.Equal(26, mixer.StripStates[0].Gain);
        });
    }

    [Fact]
    public void A_press_on_the_cap_and_a_drag_of_a_pixel_leave_a_level_above_the_scale_alone()
    {
        // fails when the drag takes the level of the fader (12) or has no slop: the first strip would be written as 12 or 21.3
        OnSta(() =>
        {
            (MixerView mixer, List<(string Block, string Name, string Value)> raised) = Shown("\"21 -6\"");
            double top = new MixerStripPlan(Height).FaderTop;
            Assert.True(mixer.Press(new Point(FirstFaderX, top), 1));
            Assert.True(mixer.Dragging);
            Assert.Equal(21, mixer.StripStates[0].Gain);   // pressed, not moved
            mixer.DragTo(new Point(FirstFaderX, top - 2), fine: false);
            Assert.Equal(21, mixer.StripStates[0].Gain);   // moved less than the slop
            mixer.CancelDrag();
            Assert.Empty(raised);
        });
    }

    [Fact]
    public void A_drag_down_from_above_the_scale_moves_the_level_from_where_it_was()
    {
        // worked out by hand: the fader is (bottom - top) px for 72 dB; 30 px down is 30 / px-per-dB dB below 21
        OnSta(() =>
        {
            (MixerView mixer, _) = Shown("\"21 -6\"");
            MixerStripPlan plan = new(Height);
            double perDb = (plan.FaderBottom - plan.FaderTop) / 72;
            Assert.True(mixer.Press(new Point(FirstFaderX, plan.FaderTop), 1));
            mixer.DragTo(new Point(FirstFaderX, plan.FaderTop + 30), fine: false);
            Assert.Equal(Math.Round(21 - (30 / perDb), 1), mixer.StripStates[0].Gain);
            Assert.True(mixer.StripStates[0].Gain > 12);   // from 21, not from 12
            mixer.CancelDrag();
        });
    }

    [Fact]
    public void A_level_can_be_set_up_to_48_dB_and_no_higher()
    {
        // fails when the change cuts at 12 again: 30 would read 12
        OnSta(() =>
        {
            (MixerView mixer, List<(string Block, string Name, string Value)> raised) = Shown("\"0 0\"");
            mixer.SetStripValue(0, "gain", 30);
            Assert.Equal(30, mixer.StripStates[0].Gain);
            mixer.SetStripValue(0, "gain", 99);
            Assert.Equal(48, mixer.StripStates[0].Gain);
            Assert.Equal(2, raised.Count);
        });
    }

    [Fact]
    public void The_status_and_the_slider_of_a_strip_tell_the_real_level()
    {
        // fails when the status leaves the level out, or the slider stops at 12
        Assert.Equal("strip a mixer, level +21 dB, above the fader scale", MixerLevels.Status("a", "mixer", 21, false, false));
        Assert.Equal("strip a mixer, level -6 dB", MixerLevels.Status("a", "mixer", -6, false, false));
        Assert.Equal("strip a mixer, level follows a curve", MixerLevels.Status("a", "mixer", 3, false, true));
        Assert.Equal(48, MixerView.MaxGain);
        OnSta(() =>
        {
            (MixerView mixer, _) = Shown("\"21 -6\"");
            Assert.True(mixer.Press(new Point(FirstFaderX, new MixerStripPlan(Height).FaderTop), 1));
            mixer.CancelDrag();
            Assert.Contains("level +21 dB, above the fader scale", mixer.StripStatus, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_search_field_of_the_Error_List_has_a_name()
    {
        // fails when the name is left out: a screen reader finds a field without a name
        OnSta(() => Assert.Equal("Search Error List", new ErrorListPanel().SearchNameForTests));
    }
}
