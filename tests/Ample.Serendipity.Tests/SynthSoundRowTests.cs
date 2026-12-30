using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests;

/// <summary>The small window of a synth without sections: the row with the sounds, its size, its controls and its keys.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class SynthSoundRowTests
{
    private static readonly string[] Buttons = ["‹", "›", "Save as…"];

    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip c at 1 for 4 {\n  notes 1:0:1:60:90\n}\n\n"
        + "synth morgan at 1 for 4 {\n  wave square\n  cutoff 2300 Hz\n  gain -15 dB\n  from c.notes -> notes\n}\n\nmaster out {\n  from morgan.audio -> audio\n}\n";

    [Fact]
    public void A_sound_that_is_not_in_the_list_is_called_own_and_the_row_is_level() => On((_, window) =>
    {
        List<FrameworkElement> all = [.. Inside(window)];
        ComboBox list = all.OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == "Sound");
        TextBlock own = all.OfType<TextBlock>().Single(x => x.Text == "Own sound");
        Assert.True(own.IsVisible);
        Assert.False(own.IsHitTestVisible);
        Assert.Equal(Middle(list, window), Middle(own, window), 0.6);
        foreach (string name in Buttons)
        {
            Button button = all.OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
            Assert.Equal(Middle(list, window), Middle(button, window), 0.6);
            Assert.Equal(list.ActualHeight, button.ActualHeight, 0.6);
        }
    });

    [Fact]
    public void The_window_is_as_small_as_its_controls_and_grows_when_the_synth_gets_sections() => On((song, window) =>
    {
        Assert.InRange(window.ActualWidth, SynthWindow.CompactWidth, SynthWindow.CompactWidth + 60);
        Assert.InRange(window.ActualHeight, 300, 620);
        Assert.DoesNotContain(Inside(window).OfType<Button>(), b => b.IsVisible && AutomationProperties.GetName(b) == "Add section");
        foreach (Knob knob in Inside(window).OfType<Knob>())
        {
            Rect at = knob.TransformToAncestor(window).TransformBounds(new Rect(knob.RenderSize));
            Assert.True(at.Left >= 0 && at.Right <= window.ActualWidth && at.Bottom <= window.ActualHeight, $"{knob.Label} stands outside the window: {at}");
        }

        // a synth without sections gets its first ones in the text: "+ Section" is for one that has them
        song.EditSong((t, _) => Ample.Language.SongEditResult.Of(
            t.Replace("  wave square\n  cutoff 2300 Hz\n", "  osc 1 { wave square }\n  filter 1 { type lowpass  cutoff 2300 Hz }\n", StringComparison.Ordinal)), "Sections");
        WpfThread.PumpUntil(() => song.Parsed?.Blocks.First(b => b.Name == "morgan").Sections.Count > 0, leastMs: 0);
        window.Refresh();
        window.UpdateLayout();
        Assert.True(window.ActualWidth > 1000, $"{window.ActualWidth} wide");
        Assert.False(window.Keys.IsVisible);
    });

    [Fact]
    public void The_wave_is_chosen_from_pictures_and_is_one_step_of_undo() => On((song, window) =>
    {
        WaveSelectControl wave = Inside(window).OfType<WaveSelectControl>().Single();
        Assert.Equal(["sine", "triangle", "saw", "square", "noise"], wave.Shapes.Select(WaveSelectControl.NameOf));
        Assert.Equal(3, wave.Index);
        string before = song.Text;
        wave.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.MouseWheelEvent });
        WpfThread.PumpUntil(() => song.Text != before, leastMs: 0);
        Assert.Contains("wave saw", song.Text, StringComparison.Ordinal);
        song.Undo();
        Assert.Equal(before, song.Text);
    });

    [Fact]
    public void A_key_plays_its_note_and_ends_it_once() => On((song, window) =>
    {
        song.SelectBlock("morgan");
        List<LiveMidiMessage> heard = [];
        window.Hear = heard.Add;
        window.Press(60, 100);
        Assert.True(window.Keys.IsLit(60));
        window.LetGo(60);
        window.LetGo(60);
        Assert.False(window.Keys.IsLit(60));
        Assert.Equal([(LiveMidiKind.NoteOn, 60, 100), (LiveMidiKind.NoteOff, 60, 0)], heard.Select(m => (m.Kind, m.Number, m.Value)));
    });

    [Fact]
    public void A_key_that_is_let_go_before_its_block_was_ready_does_not_sound() => On((song, window) =>
    {
        song.SelectBlock("c");
        List<LiveMidiMessage> heard = [];
        window.Hear = heard.Add;
        window.Press(60, 100);
        Assert.Equal("morgan", song.ChosenBlock);
        window.LetGo(60);
        int waited = 0;
        System.Windows.Threading.DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
        clock.Tick += (_, _) => waited++;
        clock.Start();
        WpfThread.PumpUntil(() => waited >= 32, leastMs: 0);   // longer than the wait for a sound
        clock.Stop();
        Assert.Empty(heard);
    });

    private static void On(Action<SongDocument, SynthWindow> check) => TrackerStudioRig.Run([], rig =>
    {
        System.IO.File.WriteAllText(rig.Session.FirstSong, Song);
        SongDocument song = new(rig.Session, rig.Session.FirstSong, Song);
        SynthWindow? window = null;
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null, leastMs: 0);
            window = new SynthWindow(song, "morgan") { ShowActivated = false };
            window.Show();
            window.UpdateLayout();
            check(song, window);
        }
        finally
        {
            window?.Close();
            song.Close();
        }
    });

    private static double Middle(FrameworkElement of, Visual window) => of.TransformToAncestor(window).Transform(new Point(0, of.ActualHeight / 2)).Y;

    private static IEnumerable<FrameworkElement> Inside(DependencyObject at)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(at, i);
            if (child is FrameworkElement element) yield return element;
            foreach (FrameworkElement deeper in Inside(child)) yield return deeper;
        }
    }
}
