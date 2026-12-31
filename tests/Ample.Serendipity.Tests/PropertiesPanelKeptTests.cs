using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// After a check the Properties panel stays as it is when nothing it shows changed, and is made again when something it reads changed; an edit in a kept
/// panel is applied (its editors take the revision of the song the panel now stands for).
/// </summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class PropertiesPanelKeptTests
{
    private const string Song = "composition \"n\" { ample 1  tempo 120  master-seed 1 }\n\n"
        + "tremolo t {\n  rate 6\n  depth 70\n}\n\n"
        + "tremolo u {\n  rate 3\n}\n\n"
        + "compressor c {\n  threshold -20 dB\n}\n";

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

    // waits until the check of the newest text has run
    private static void Settle(SongDocument doc) => WpfThread.PumpUntilChecked(doc);

    private static BlockNode Node(SongDocument doc, string name) => doc.Parsed!.Blocks.First(b => b.Name == name);

    private static async Task Run(Action<SongDocument, PropertiesPanel> body)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-kept-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session, Path.Combine(project, "kept.amplet"), Song);
            Settle(doc);
            PropertiesPanel panel = new();
            Window win = new() { Width = 400, Height = 700, Content = panel };
            win.Show();
            try
            {
                body(doc, panel);
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public Task A_check_after_an_edit_of_another_block_keeps_the_panel() => Run((doc, panel) =>
    {
        panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        Assert.Equal(1, panel.Builds);
        doc.SetParameter("u", "rate", "5");
        Settle(doc);
        panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        Assert.Equal(1, panel.Builds);
    });

    [Fact]
    public Task A_check_after_an_edit_of_the_block_itself_makes_the_panel_again() => Run((doc, panel) =>
    {
        panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        doc.SetParameter("t", "depth", "40%");
        Settle(doc);
        panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        Assert.Equal(2, panel.Builds);
    });

    // Pins: the header was looked for on two lines; a block written with the other name of its type (meow is a miauw) was then the comment above it, without its last line
    [Theory]
    [InlineData("meow cat { from m.notes -> notes }")]
    [InlineData("meow cat {\n  from m.notes -> notes }")]
    [InlineData("miauw cat {\n  from m.notes -> notes\n}")]
    public void The_text_of_a_block_is_its_own_lines_whatever_stands_above_it(string written)
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        AmpleDocument song = Parser.Parse("composition \"n\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip m {\n  melody \"c4:4\"\n}\n# cat, a miauw\n" + written + "\n", spec);
        BlockNode cat = song.Blocks.Single(b => b.Name == "cat");
        Assert.Equal("miauw", cat.Type);
        Assert.Equal(written + "\n", PropertiesPanel.BlockText(song, cat));
    }

    [Fact]
    public Task A_check_after_a_tempo_change_makes_the_panel_again() => Run((doc, panel) =>
    {
        panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        doc.SetSongTempo("140");
        Settle(doc);
        panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        Assert.Equal(2, panel.Builds);
    });

    [Fact]
    public Task A_new_block_makes_the_panel_of_a_block_with_a_key_input_again_and_keeps_another() => Run((doc, panel) =>
    {
        panel.ShowChecked(Node(doc, "c"), doc.Spec, doc);
        doc.AddBlock("tremolo");
        Settle(doc);
        panel.ShowChecked(Node(doc, "c"), doc.Spec, doc);
        Assert.Equal(2, panel.Builds);   // the sidechain choices hold the new block

        panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        Assert.Equal(3, panel.Builds);   // another block: made
        doc.AddBlock("tremolo");
        Settle(doc);
        panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        Assert.Equal(3, panel.Builds);   // no key input: nothing it shows changed
    });

    [Fact]
    public Task A_plain_show_always_makes_the_panel_again() => Run((doc, panel) =>
    {
        panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        panel.Show(Node(doc, "t"), doc.Spec, doc);
        Assert.Equal(2, panel.Builds);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task An_edit_in_a_kept_panel_is_applied_after_checks_that_kept_it(int checks) => Run((doc, panel) =>
    {
        List<OwnedPropertyEdit<SongDocument>> edits = [];
        panel.ParameterChanged += edits.Add;
        panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        for (int i = 1; i <= checks; i++)
        {
            doc.SetParameter("u", "rate", (3 + i).ToString(CultureInfo.InvariantCulture));
            Settle(doc);
            panel.ShowChecked(Node(doc, "t"), doc.Spec, doc);
        }

        Assert.Equal(1, panel.Builds);   // kept through every check
        Slider depth = Find<Slider>(panel).First(s => s.Maximum == 100);
        depth.Value = 15;
        depth.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseUpEvent });
        WpfThread.PumpUntil(() => edits.Count == 1, 0, 10_000);
        OwnedPropertyEdit<SongDocument> edit = edits[0];
        Assert.Equal("depth", edit.Parameter);
        bool applied = edit.TryApply(_ => true, song => song.Revision, (song, block, name, value) => song.SetParameter(block, name, value));
        Assert.True(applied, $"the edit was dropped: made for revision {edit.Revision}, the song is at {doc.Revision}");
        Settle(doc);
        Assert.Contains(Node(doc, "t").Parameters, p => p.Name == "depth" && p.Value.StartsWith("15", StringComparison.Ordinal));
    });
}
