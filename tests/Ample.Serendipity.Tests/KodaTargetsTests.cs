using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Koda can be pointed at nearly everything: a point of the window gives the thing under it, found by going up from the element there. A view that draws its own
/// things names the very thing; a row gives what it was told to give; anything else with a name is a named part of its panel. No real mouse: the point is given.
/// </summary>
public sealed class KodaTargetsTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static BlockGraph Graph(string blocks) =>
        BlockGraph.From(Parser.Parse("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n" + blocks, Spec, new ParseOptions { RequireProjectLine = false }), Spec);

    private static void Lay(FrameworkElement area, double width = 800, double height = 500)
    {
        area.Measure(new Size(width, height));
        area.Arrange(new Rect(0, 0, width, height));
        area.UpdateLayout();
    }

    private static Point Middle(FrameworkElement element, UIElement root) =>
        element.TransformToAncestor(root).Transform(new Point(element.ActualWidth / 2, element.ActualHeight / 2));

    [Fact]
    public void A_row_that_was_given_a_thing_gives_that_thing_also_through_what_is_drawn_inside_it() => WpfThread.Run(() =>
    {
        TextBlock label = new() { Text = "gain" };
        Border row = new() { Child = label, Background = System.Windows.Media.Brushes.Black, Width = 200, Height = 24 };
        string value = "-3 dB";
        KodaTargets.SetItem(row, () => KodaItems.Field("bass", "synth", "gain", value));
        Grid area = new();
        area.Children.Add(row);
        Lay(area);
        KodaPick? pick = KodaTargets.At(area, Middle(label, area));
        Assert.Equal("The user is looking at the field gain (now: -3 dB) of the block bass (a synth).", pick?.Item.Says);
        Assert.Same(row, pick!.Owner);
        Assert.Equal(new Rect(0, 0, 200, 24), pick.Bounds());
        value = "-6 dB";   // the row says what it holds when it is asked, not what it held when it was made
        Assert.Contains("(now: -6 dB)", KodaTargets.At(area, Middle(label, area))!.Item.Says, StringComparison.Ordinal);
    });

    [Fact]
    public void Anything_with_a_name_is_a_named_part_of_its_panel_with_its_tip_and_its_value() => WpfThread.Run(() =>
    {
        ToggleButton loop = new() { Content = "L", ToolTip = "Play the chosen bars again and again", IsChecked = true, Width = 40, Height = 24 };
        AutomationProperties.SetName(loop, "Loop");
        TextBox secret = new() { Text = "hunter2", Width = 80, Height = 24 };
        AutomationProperties.SetName(secret, "Password");
        Border nameless = new() { Background = System.Windows.Media.Brushes.Black, Width = 40, Height = 24 };
        StackPanel bar = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        KodaTargets.SetArea(bar, "the transport bar");
        bar.Children.Add(loop);
        bar.Children.Add(secret);
        Grid area = new();
        area.Children.Add(bar);
        area.Children.Add(nameless);
        nameless.HorizontalAlignment = HorizontalAlignment.Right;
        nameless.VerticalAlignment = VerticalAlignment.Bottom;
        Lay(area);
        KodaItem item = KodaTargets.At(area, Middle(loop, area))!.Item;
        Assert.Equal("part", item.Kind);
        Assert.Equal("The user is looking at \"Loop\" in the transport bar. Its tip says: Play the chosen bars again and again Its value now: on.", item.Says);
        Assert.DoesNotContain("hunter2", KodaTargets.At(area, Middle(secret, area))!.Item.Says, StringComparison.Ordinal);   // a secret never goes into a question
        Assert.Null(KodaTargets.At(area, Middle(nameless, area)));   // nothing with a name there: Koda is puzzled, it does not guess
        Assert.Null(KodaTargets.At(area, Middle(loop, area), skip: bar));   // Koda's own parts are never a thing to look at
    });

    [Fact]
    public void On_the_board_a_point_gives_the_very_card_and_two_cards_of_the_same_type_are_two_things() => WpfThread.Run(() =>
    {
        BlockGraphView board = new();
        board.Show(Graph("reverb a {\n  mix 25\n}\n\nreverb b {\n  mix 25\n}\n"));
        Grid area = new();
        area.Children.Add(board);
        Lay(area);
        Rect a = board.CardRectInView("a")!.Value, b = board.CardRectInView("b")!.Value;
        KodaPick first = KodaTargets.At(area, new Point(a.X + (a.Width / 2), a.Y + 8))!;
        KodaPick second = KodaTargets.At(area, new Point(b.X + (b.Width / 2), b.Y + 8))!;
        Assert.Equal(("block", "a", "reverb"), (first.Item.Kind, first.Item.Block, first.Item.Type));
        Assert.Equal(("block", "b", "reverb"), (second.Item.Kind, second.Item.Block, second.Item.Type));
        Assert.NotEqual(first.Item.Key, second.Item.Key);
        Assert.Equal(b, second.Bounds());   // the line of Koda ends on the card it is about
        second.Choose!();
        Assert.Equal(["b"], board.SelectedBlocks);
    });

    [Fact]
    public void On_the_board_a_group_is_said_with_every_block_in_it_and_a_port_with_what_it_carries() => WpfThread.Run(() =>
    {
        BlockGraph graph = Graph("synth s {\n}\n\nreverb hall {\n  from s.audio -> audio\n}\n\nmaster m {\n  from hall.audio -> audio\n}\n");
        BlockGraphView board = new() { KodaTypeOf = name => graph.Nodes.FirstOrDefault(n => n.Name == name)?.Type };
        board.Show(BlockGroups.Shown(graph, [new BoardGroup("g1", "Lead", ["s", "hall"])], null));
        Grid area = new();
        area.Children.Add(board);
        Lay(area);
        Rect card = board.CardRectInView("g1")!.Value;
        KodaItem group = KodaTargets.At(area, new Point(card.X + (card.Width / 2), card.Y + 8))!.Item;
        Assert.Equal("The user is looking at the group Lead, a box around 2 blocks: s (a synth), hall (a reverb).", group.Says);
        string input = graph.Nodes.Single(n => n.Name == "m").Inputs[0];
        Rect port = board.PortBox("m", input, output: false) ?? throw new InvalidOperationException($"the port {input} of the master is not on the board");
        KodaItem at = KodaTargets.At(area, new Point(port.X + (port.Width / 2), port.Y + (port.Height / 2)))!.Item;
        Assert.Equal(("port", "m"), (at.Kind, at.Block));
        Assert.StartsWith("The user is looking at the input port \"", at.Says, StringComparison.Ordinal);
    });

    [Fact]
    public void Koda_keeps_a_line_to_every_thing_it_looks_at_and_lets_go_of_one_alone() => WpfThread.Run(() =>
    {
        KodaGaze gaze = new();
        bool first = true, second = true;
        gaze.Look(() => new Rect(10, 10, 20, 20), () => first);
        gaze.LookAlso(() => new Rect(60, 10, 20, 20), () => second);
        gaze.LookAlso(() => new Rect(90, 10, 20, 20), () => true);
        Assert.Equal(3, gaze.Looks);
        gaze.Aim(() => new Rect(200, 10, 1, 1), () => true);   // the line of the next aim takes none of them away
        Assert.Equal((3, 4), (gaze.Looks, gaze.Count));
        gaze.Look(() => new Rect(10, 10, 20, 20), () => first);   // a new look without Shift starts again
        Assert.Equal(1, gaze.Looks);
        for (int i = 0; i < 40; i++) gaze.LookAlso(() => new Rect(60, 10, 20, 20), () => true);
        Assert.Equal(KodaItems.Most, gaze.Looks);   // never a web of lines
    });

    [Fact]
    public void The_block_of_a_place_in_the_text_is_the_block_around_that_place_not_the_first_that_holds_the_same_text() => WpfThread.Run(() =>
    {
        const string Song = "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\nreverb a {\n  mix 25\n}\n\nreverb b {\n  mix 25\n}\n";
        AmpleDocument doc = Parser.Parse(Song, Spec, new ParseOptions { RequireProjectLine = false });
        int second = Song.LastIndexOf("  mix 25", StringComparison.Ordinal);
        Assert.Equal("b", KodaExplain.BlockAt(doc, second)?.Name);
        Assert.Equal("a", KodaExplain.BlockAt(doc, Song.IndexOf("  mix 25", StringComparison.Ordinal))?.Name);
        Assert.Null(KodaExplain.BlockAt(doc, Song.IndexOf("\n\nreverb b", StringComparison.Ordinal) + 1));   // the empty line between two blocks is in neither
        // the explanation of the selected line is about the block the selection is in
        KodaSubject subject = KodaSubject.Of("song.amplet", [KodaItems.Code("song.amplet", Song, second, second + 8, "b")], pointed: false);
        KodaLocalAnswer? answer = KodaExplain.Local(subject, doc, Spec);
        Assert.NotNull(answer);
        Assert.Contains("b", answer!.Title + " " + answer.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("block a", answer.Title + " " + answer.Text + " " + answer.More, StringComparison.Ordinal);
    });

    [Fact]
    public void A_question_about_several_things_names_every_one_of_them() => WpfThread.Run(() =>
    {
        KodaItem[] items = [KodaItems.Block("bass", "synth"), KodaItems.Field("hall", "reverb", "mix", "25"), KodaItems.Port("m", output: false, "audio", "audio")];
        KodaSubject subject = KodaSubject.Of("song.amplet", items, pointed: true);
        string asked = subject.Ask("how do these work together?");
        Assert.StartsWith("how do these work together?\n\n(The user is looking at 3 things together", asked, StringComparison.Ordinal);
        foreach (KodaItem item in items) Assert.Contains(item.Says, asked, StringComparison.Ordinal);
        Assert.Contains("./project/song.amplet", asked, StringComparison.Ordinal);
        Assert.Equal("Looking at bass and mix of hall and the audio input of m in song.amplet", subject.Label);
    });
}
