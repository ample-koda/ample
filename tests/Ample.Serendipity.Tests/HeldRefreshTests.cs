using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>An editor window that is made again (a check of the song, coming to the front) leaves the knob that is held in its place until the mouse is let go.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class HeldRefreshTests
{
    private const string Head = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n";
    private const string Synth = Head + "synth lead at 1 for 4 {\n  osc 1 { wave saw  octave -1 }\n  amp { attack 1 ms }\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
    private const string Drum = Head + "drum-voice lead at 1 for 4 {\n  voice kick { preset 808-kick }\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    [Fact]
    public void A_synth_window_keeps_the_knob_that_is_held() => On(Synth, song =>
    {
        SynthWindow window = new(song, "lead") { ShowActivated = false };
        return (window, window.Refresh, window.Held);
    }, w => Inside(w).OfType<KnobControl>().Single(k => AutomationProperties.GetName(k) == "octave of osc1 knob"));

    [Fact]
    public void A_drum_voice_window_keeps_the_control_that_is_held() => On(Drum, song =>
    {
        DrumVoiceWindow window = new(song, "lead") { ShowActivated = false };
        return (window, window.Refresh, window.Held);
    }, w => Inside(w).OfType<System.Windows.Controls.Slider>().First());

    private static void On(string text, Func<SongDocument, (Window Window, Action Refresh, HeldRefresh Held)> open, Func<Window, FrameworkElement> find) =>
        TrackerStudioRig.Run([], rig =>
        {
            File.WriteAllText(rig.Session.FirstSong, text);
            SongDocument song = new(rig.Session, rig.Session.FirstSong, text);
            Window? window = null;
            try
            {
                WpfThread.PumpUntil(() => song.Parsed is not null, leastMs: 0);
                (window, Action refresh, HeldRefresh held) = open(song);
                window.Show();
                window.UpdateLayout();
                FrameworkElement knob = find(window);
                held.CaptureSource = () => knob;   // stands for the mouse capture
                refresh();
                window.UpdateLayout();
                Assert.Same(knob, find(window));
                held.Release();
                Assert.Same(knob, find(window));   // still held

                held.CaptureSource = () => null;
                held.Release();
                window.UpdateLayout();
                Assert.NotSame(knob, find(window));   // what waited came

                // let go with a value that the model does not have yet: the check of the new text draws the window, not the old model
                FrameworkElement next = find(window);
                held.CaptureSource = () => next;
                refresh();
                song.ParsedRevision = song.Revision - 1;
                held.CaptureSource = () => null;
                held.Release();
                Assert.Same(next, find(window));

                // a mouse that is held elsewhere (a menu, another window) holds nothing here
                held.CaptureSource = () => window;
                refresh();
                window.UpdateLayout();
                Assert.NotSame(next, find(window));
            }
            finally
            {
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
