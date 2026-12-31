using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>The envelope of the synth window is heard while it moves, as its knobs are: the faders and the drawn graph send their values to the sound.</summary>
[Collection(KnobTapeAlone.Name)]
[KnobsClean]
public sealed class SynthEnvelopeHeardTests
{
    private const string Song = """
        composition "e" { ample 4  tempo 120  master-seed 7 }

        midi-clip tune at 1 for 1 {
          notes 1:0:1:60:100
        }

        synth lead at 1 for 1 {
          osc 1 { wave saw }
          amp { attack 220 ms  decay 300 ms  sustain 80 %  release 200 ms }
          from tune.notes -> notes
        }

        master out {
          from lead.audio -> audio
        }
        """;

    // Pins: the faders of the envelope sent nothing while they moved
    [Fact]
    public void A_fader_of_the_envelope_is_heard_while_it_moves() => On((window, heard) =>
    {
        FaderControl fader = Inside(window).OfType<FaderControl>().First(f => System.Windows.Automation.AutomationProperties.GetName(f) == "attack fader of amp");
        fader.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Up) { RoutedEvent = UIElement.KeyDownEvent });
        Assert.Contains(heard, t => t.Contains("lead.amp.attack ", StringComparison.Ordinal));
    });

    // Pins: the drawn envelope sent nothing while a handle was dragged
    [Fact]
    public void A_handle_of_the_drawn_envelope_is_heard_while_it_is_dragged() => On((window, heard) =>
    {
        EnvEditor graph = Inside(window).OfType<EnvEditor>().First();
        (double X, double Y)[] points = EnvShape.Points(graph.ActualWidth, graph.ActualHeight - 24, 220, 300, 80, 200);
        graph.Press(new Point(points[0].X, points[0].Y + 20));
        graph.Drag(new Point(points[0].X + 30, points[0].Y + 20));
        Assert.Contains(heard, t => t.Contains("lead.amp.attack ", StringComparison.Ordinal));
        Assert.DoesNotContain(heard, t => t.Contains("lead.amp.release ", StringComparison.Ordinal));   // only what the handle moves
    });

    // what was heard and not written, at each moment it changed
    private static void On(Action<SynthWindow, List<string>> check) => TrackerStudioRig.Run([], rig =>
    {
        System.IO.File.WriteAllText(rig.Session.FirstSong, Song);
        SongDocument song = new(rig.Session, rig.Session.FirstSong, Song);
        SynthWindow? window = null;
        Func<SongDocument?>? shown = KnobTape.Shown;
        List<string> heard = [];
        void Note() => heard.Add(CurveTurns.Now.TextOf(song.Path, "lead"));
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null, leastMs: 0);
            KnobTape.Shown = () => song;
            CurveTurns.Turned += Note;
            window = new SynthWindow(song, "lead") { ShowActivated = false };
            window.Show();
            window.UpdateLayout();
            check(window, heard);
        }
        finally
        {
            CurveTurns.Turned -= Note;
            CurveTurns.Release();
            KnobTape.Shown = shown;
            window?.Close();
            song.Close();
        }
    });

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
