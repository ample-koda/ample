using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>I1: a notes row of the Sequencer in the piano roll: what it reads, which rows it takes, what it says, and the grey notes of the other channels.</summary>
public sealed class RowRollTests
{
    private const string Beat = "sequencer 1\n"
        + "channel lead notes\nchannel keys gm program=4\nchannel old gm ppq=480\nchannel sing llama\nchannel kick drum sample=samples/kick.wav\nchannel strum guitar\n"
        + "pattern a bars=2\n  lead 1:3:1:60:96;tie=0 2:0:1:60:96;tie=0\n  keys 1:0:1:48:96;bend=200\n";

    private static SeqChannel Channel(string name) => SequenceFile.Parse(Beat).Channels.First(c => c.Name == name);

    [Fact]
    public void A_row_is_read_in_time_order() =>
        Assert.Equal([new RowNote(1, 2, 0.5, 72, 90), new RowNote(2, 0, 1, 60, 100)], RowRoll.Read("2:0:1:60:100 1:2:0.5:72:90"));

    [Theory]
    [InlineData("=euclid(3,8)")]
    [InlineData("x...x...")]
    public void A_formula_or_steps_give_no_notes(string row) => Assert.Empty(RowRoll.Read(row));

    [Fact]
    public void The_start_counts_from_the_pattern_start() => Assert.Equal(6.5, RowRoll.StartOf(new RowNote(2, 2.5, 1, 60, 100), 4));

    [Theory]
    [InlineData("lead", "1:0:1:60:96", null)]
    [InlineData("lead", "", null)]                      // an empty row is where the first note is drawn
    [InlineData("sing", "", null)]
    [InlineData("lead", "= euclid(3,8)", "formula")]
    [InlineData("kick", "x...", "steps")]
    [InlineData("strum", "D...", "a strum")]
    [InlineData("old", "1:0:480:60:96", "ppq 480")]     // drawn as beats it would be 480 beats long, and be written back so
    public void The_roll_takes_a_row_of_notes_in_beats_and_says_why_it_takes_no_other(string channel, string row, string? why)
    {
        string? said = RowRoll.WhyNot(Channel(channel), row);
        if (why is null) Assert.Null(said);
        else Assert.Contains(why, said, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("lead", true)]
    [InlineData("keys", false)]
    [InlineData("sing", false)]
    public void A_new_note_over_a_bar_line_is_told_where_the_channel_strikes_it_again(string channel, bool told)
    {
        const string One = "1:3:1:60:96", Tied = "1:3:1:60:96;tie=0 2:0:1:60:96;tie=0";
        Assert.Equal(told, RowRoll.AboutTies(Channel(channel), One, Tied) is not null);
        Assert.Null(RowRoll.AboutTies(Channel(channel), Tied, Tied + " 2:2:1:60:96"));   // it is said once, not at every change
        Assert.Null(RowRoll.AboutTies(Channel(channel), Tied, One));
    }

    [Fact]
    public void The_roll_writes_what_a_row_holds_marks_and_ties_with_it() => WpfThread.Run(() =>
    {
        const string Row = "1:0:1:48:96;bend=200 1:3:1:60:96;tie=0 2:0:1:60:96;tie=0";
        PianoRollView roll = new() { Width = 900, Height = 420 };
        List<string> seen = [];
        roll.NotesChanged += seen.Add;
        roll.Show(Row, 4, 2);
        Assert.Equal([(0.0, 1.0), (3.0, 2.0)], roll.AllNotes.Select(n => (n.Start, n.Length)));   // the note over the bar line is one note
        roll.SelectAll();
        Assert.True(roll.RunCommand("roll-copy"));
        Assert.True(roll.RunCommand("roll-cut"));
        Assert.Equal([string.Empty], seen);   // no notes: the row goes out of the pattern
        SongEditResult made = SequenceEdits.SetRow(Beat, "a", "lead", Row);
        Assert.True(made.Ok, made.Error);
        Assert.Contains(Row, made.Text, StringComparison.Ordinal);
    });

    [Fact]
    public void The_other_channels_stand_grey_behind_the_notes()
    {
        IReadOnlyList<GhostNote> grey = RollGhosts.OfTexts([("keys", "1:0:1:48:96"), ("lead", "1:3:1:60:96;tie=0 2:0:1:60:96;tie=0")], 4);
        Assert.Equal([new GhostNote(0, 1, 48, "keys"), new GhostNote(3, 2, 60, "lead")], grey);
        Assert.Equal(RollGhosts.MaxNotes, RollGhosts.OfTexts([("many", string.Join(' ', Enumerable.Range(0, 5000).Select(i => $"{(i / 4) + 1}:{i % 4}:1:60:96")))], 4).Count);
    }

    [Fact]
    public void A_letter_is_a_letter_in_a_menu_a_list_and_a_tree_that_find_a_line_by_typing() => WpfThread.Run(() =>
    {
        MenuItem inner = new() { Header = "_Blocks" }, top = new() { Header = "_View", Items = { inner } };
        Menu menu = new() { Items = { top } };
        Assert.True(MainWindow.TypesText(top));
        Assert.True(MainWindow.TypesText(inner));
        Assert.True(MainWindow.TypesText(menu));
        ContextMenu context = new() { Items = { new MenuItem { Header = "_Delete" } } };
        Assert.True(MainWindow.TypesText(context));
        ComboBoxItem choice = new() { Content = "saw" };
        Assert.True(MainWindow.TypesText(new ComboBox { Items = { choice } }));
        Assert.True(MainWindow.TypesText(choice));
        ListBoxItem line = new() { Content = "one" };
        ListBox list = new() { Items = { line } };
        Assert.True(list.IsTextSearchEnabled);
        Assert.True(MainWindow.TypesText(line));
        TreeViewItem leaf = new() { Header = "leaf" };
        TreeView found = new() { IsTextSearchEnabled = true, Items = { new TreeViewItem { Header = "branch", Items = { leaf } } } };
        Assert.True(MainWindow.TypesText(leaf));
        found.IsTextSearchEnabled = false;
        Assert.False(MainWindow.TypesText(leaf));   // a tree that does not search by typing has no use for the letter
        Assert.True(MainWindow.TypesText(new TextBox()));
        Assert.False(MainWindow.TypesText(new Button()));
        Assert.False(MainWindow.TypesText(new ToggleButton()));
        Assert.False(MainWindow.TypesText(new PianoRollView()));
        Assert.False(MainWindow.TypesText(null));
    });
}
