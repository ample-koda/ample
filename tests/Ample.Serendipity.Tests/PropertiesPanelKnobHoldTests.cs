using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>A refresh of the properties panel that arrives while a knob is held does not move that knob (the owner's report: the knob fights back while it is turned).</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class PropertiesPanelKnobHoldTests
{
    private const string Head = "composition \"n\" { ample 1  tempo 120  master-seed 1 }\n\n";

    private static string Song(int threshold) => Head + "compressor c at 1 for 4 {\n  threshold -" + threshold + " dB\n}\n";

    private static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is T t) yield return t;
            foreach (T inner in Find<T>(d)) yield return inner;
        }
    }

    private static void Pump(int ms)
    {
        DispatcherFrame frame = new();
        DispatcherTimer t = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }

    [Fact]
    public async Task A_refresh_is_held_back_while_the_knob_moves_applies_when_it_rests_and_a_stale_one_never_moves_it()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-hold-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "ample-hold-" + Guid.NewGuid().ToString("N")[..8], "hold.amplet");
                SongDocument older = new(session, path, Song(30));
                SongDocument newer = new(session, path, Song(18));
                WpfThread.PumpUntil(() => older.Parsed is not null && newer.Parsed is not null);   // the first parses (slower under a full run)
                PropertiesPanel panel = new();
                panel.Show(older.Parsed!.Blocks.First(b => b.Name == "c"), older.Spec, older);
                Window win = new() { Width = 400, Height = 700, Content = panel };
                win.Show();
                Pump(300);
                Knob Threshold() => Find<Knob>(panel).First(k => k.Label == "Threshold");
                Knob held = Threshold();
                Assert.Equal(-30, held.Value);
                long now = 10_000;
                panel.NowMs = () => now;
                panel.CaptureSource = () => held;   // the held knob (stands for the mouse capture)
                newer.ParsedRevision = 10;
                panel.NoteKnobMove(newer.ParsedRevision);

                // (a) within the quiet time of a move: the refresh waits and the held knob stays on the screen
                now += PropertiesPanel.KnobQuietMs - 50;
                panel.Show(newer.Parsed!.Blocks.First(b => b.Name == "c"), newer.Spec, newer);
                Assert.True(panel.RefreshWaiting);
                Assert.Same(held, Threshold());
                Assert.Equal(-30, held.Value);

                // (b) still for the quiet time: the refresh happens although the knob is held, and the knob that is shown holds the value of the user
                now += 100;
                panel.ReleaseHold();
                Assert.False(panel.RefreshWaiting);
                Assert.NotSame(held, Threshold());
                Assert.Equal(-30, Threshold().Value);

                // (c) a refresh of a text older than the document at the last move never moves the knob, however long it has been still
                Pump(300);   // the new knob is laid out (it is in the visual tree of the panel)
                Knob again = Threshold();
                panel.CaptureSource = () => again;
                panel.NoteKnobMove(20);
                now += 10 * PropertiesPanel.KnobQuietMs;
                panel.Show(newer.Parsed!.Blocks.First(b => b.Name == "c"), newer.Spec, newer);   // its ParsedRevision (10) is older than 20
                Assert.False(panel.RefreshWaiting);
                Assert.Same(again, Threshold());
                Assert.Equal(-30, again.Value);

                // released: a refresh shows the document
                panel.CaptureSource = () => null;
                newer.ParsedRevision = 30;
                panel.Show(newer.Parsed!.Blocks.First(b => b.Name == "c"), newer.Spec, newer);
                Assert.Equal(-18, Threshold().Value);
                win.Close();
            }
            catch (Exception ex) { failed = ex; }
        });
        Assert.Null(failed);
    }
}
