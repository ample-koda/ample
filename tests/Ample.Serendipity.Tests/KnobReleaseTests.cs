using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The owner's report on the live knobs: a knob that is let go, most of all when the Studio lags, jumps back to an earlier value instead of staying where
/// it was let go. A second turn before the check of the first has landed was dropped (the panel's stamp was older than the song after its own write) and the
/// check then showed the first value; a refresh that waited for the release, or the card of the board, showed the value from before the turn until the
/// check. Each kind of control: the knob of an effect panel, a row slider, a section knob, a card dial, a refresh after the release.
/// </summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class KnobReleaseTests
{
    private const string Text = "composition \"n\" { ample 1  tempo 120  master-seed 1 }\n\n"
        + "tremolo t {\n  rate 6\n  depth 70\n  shape square\n}\n\n"
        + "compressor c {\n  threshold -30 dB\n}\n\n"
        + "synth lead {\n  gain -6 dB\n  osc 2 {\n    level -6\n  }\n}\n";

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

    private static BlockNode Node(SongDocument doc, string name) => doc.Parsed!.Blocks.First(b => b.Name == name);

    // the line of a parameter of a block as the text has it now
    private static string Line(SongDocument doc, string start) =>
        doc.Text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(start, StringComparison.Ordinal)) ?? string.Empty;

    // the panel of a block, its edits applied as the Studio applies them (MainWindow.ApplyPropertyEdit); no check refreshes it, as when the check lags
    private static async Task Run(string block, Action<SongDocument, PropertiesPanel> body)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-release-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session, Path.Combine(project, "release.amplet"), Text);
            WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
            PropertiesPanel panel = new();
            panel.ParameterChanged += edit => edit.TryApply(_ => true, s => s.Revision, (s, b, n, v) => s.SetParameter(b, n, v));
            Window win = new() { Width = 420, Height = 800, Content = panel };
            win.Show();
            try
            {
                panel.Show(Node(doc, block), doc.Spec, doc);
                WpfThread.PumpUntil(() => true, 200, 5_000);
                body(doc, panel);
            }
            catch (Exception ex)
            {
                failed = ex;
            }
            finally
            {
                win.Close();
            }
        });
        Assert.Null(failed);
    }

    // waits for the writes queued after the input (at Normal), never long enough to need the check
    private static void Written(SongDocument doc, Func<string, bool> done) => WpfThread.PumpUntil(() => done(doc.Text), 0, 5_000);

    [Fact]
    public Task A_second_turn_of_an_effect_knob_before_the_check_is_written() => Run("c", (doc, panel) =>
    {
        Knob Threshold() => Find<Knob>(panel).First(k => k.Label == "Threshold");
        Threshold().SetAndCommit(-24);
        Written(doc, _ => Line(doc, "threshold").Contains("-24", StringComparison.Ordinal));
        Threshold().SetAndCommit(-12);
        Written(doc, _ => Line(doc, "threshold").Contains("-12", StringComparison.Ordinal));
        Assert.Equal(-12, Threshold().Value);
    });

    [Fact]
    public Task A_row_slider_is_written_on_a_second_release_also_back_to_where_it_started() => Run("t", (doc, panel) =>
    {
        Slider depth = Find<Slider>(panel).First(s => s.Maximum == 100);
        void Release(double value)
        {
            depth.Value = value;
            depth.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseUpEvent });
        }

        Release(15);
        Written(doc, _ => Line(doc, "depth").StartsWith("depth 15", StringComparison.Ordinal));
        Release(40);
        Written(doc, _ => Line(doc, "depth").StartsWith("depth 40", StringComparison.Ordinal));
        Release(70);   // the value the panel was made with: written all the same, the song has 40
        Written(doc, _ => Line(doc, "depth").StartsWith("depth 70", StringComparison.Ordinal));
    });

    [Fact]
    public Task A_choice_is_written_on_a_second_pick_also_back_to_what_the_panel_was_made_with() => Run("t", (doc, panel) =>
    {
        ComboBox shape = Find<ComboBox>(panel).First(c => c.Items.Contains("gate"));
        Assert.Equal("square", shape.SelectedItem);
        shape.SelectedItem = "saw-up";
        Written(doc, _ => Line(doc, "shape") == "shape saw-up");
        shape.SelectedItem = "square";   // the value the panel was made with: written all the same, the song has saw-up
        Written(doc, _ => Line(doc, "shape") == "shape square");
    });

    [Fact]
    public Task A_section_knob_is_written_on_a_second_release_before_the_check() => Run("lead", (doc, panel) =>
    {
        KnobControl knob = Find<KnobControl>(panel).First();
        Raise(knob, "Committed", 0.2);
        Written(doc, text => text != Text);
        string first = doc.Text;
        Raise(knob, "Committed", 0.8);
        Written(doc, text => text != first);
    });

    [Fact]
    public Task A_refresh_that_waited_for_the_release_does_not_show_the_value_from_before_the_turn() => Run("c", (doc, panel) =>
    {
        Knob held = Find<Knob>(panel).First(k => k.Label == "Threshold");
        long now = 10_000;
        panel.NowMs = () => now;
        panel.CaptureSource = () => held;   // the held knob (stands for the mouse capture)
        panel.NoteKnobMove(doc.Revision);
        panel.Show(Node(doc, "c"), doc.Spec, doc);   // a refresh while it moves (the check of the text before the turn): it waits
        Assert.True(panel.RefreshWaiting);

        // the release, as the knob raises it: the capture goes (the refresh is let go), then the value is written
        panel.CaptureSource = () => null;
        held.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent });
        held.SetAndCommit(-12);
        Written(doc, _ => Line(doc, "threshold").Contains("-12", StringComparison.Ordinal));
        WpfThread.PumpUntil(() => !panel.RefreshWaiting, 100, 5_000);
        Assert.Equal(-12, Find<Knob>(panel).First(k => k.Label == "Threshold").Value);
    });

    [Fact]
    public void A_card_dial_that_is_let_go_stays_there_until_the_next_graph()
    {
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        AmpleDocument song = Parser.Parse(Text, spec, new ParseOptions { RequireProjectLine = false });
        WpfThread.Run(() =>
        {
            BlockGraphView board = new() { CardFace = _ => [new CardFaceItem("Lvl", 0.2, "20") { Property = "level", Max = 100 }] };
            board.Show(BlockGraph.From(song, spec));
            List<string> written = [];
            board.CardDialChanged += (_, _, value) => written.Add(value);
            GraphNode node() => BlockGraph.From(song, spec).Nodes.First(n => n.Name == "t");

            // a turn from 0.2 to 0.7, let go
            FieldInfo dialTurn = typeof(BlockGraphView).GetField("dialTurn", BindingFlags.Instance | BindingFlags.NonPublic)!;
            MethodInfo mouseUp = typeof(BlockGraphView).GetMethod("OnMouseUp", BindingFlags.Instance | BindingFlags.NonPublic)!;
            dialTurn.SetValue(board, ((string, int, double, double, double)?)("t", 0, 0d, 0.2, 0.7));
            mouseUp.Invoke(board, [new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseUpEvent }]);
            Assert.Equal(["70"], written);
            Assert.Equal(0.7, board.FaceOf(node())[0].Part, 6);   // the graph still has the text before the write: the dial stays where it was let go
            Assert.Equal("70", board.FaceOf(node())[0].Value);

            board.Show(BlockGraph.From(song, spec));   // the graph of the next check says what is written
            Assert.Equal(0.2, board.FaceOf(node())[0].Part, 6);

            // a turn whose write is refused: the dial shows the written value again
            dialTurn.SetValue(board, ((string, int, double, double, double)?)("t", 0, 0d, 0.2, 0.9));
            mouseUp.Invoke(board, [new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseUpEvent }]);
            Assert.Equal(0.9, board.FaceOf(node())[0].Part, 6);
            board.DialNotWritten("t", "level");
            Assert.Equal(0.2, board.FaceOf(node())[0].Part, 6);
        });
    }

    // raises an event of the knob as the mouse would (the field behind a field-like event holds its handlers)
    private static void Raise(KnobControl knob, string name, double position) =>
        ((Action<double>?)typeof(KnobControl).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(knob))?.Invoke(position);
}
