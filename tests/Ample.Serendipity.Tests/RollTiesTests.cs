using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>A note over a bar line (issue 10): one note in the roll and tied pieces in the text, from the cases the web roll reads too (web/lib/test/tied-notes.test.mjs).</summary>
public sealed class RollTiesTests
{
    private static JsonArray Cases() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "tied-notes.json")))!["cases"]!.AsArray();

    private static TheoryData<string> NamesWith(string? part)
    {
        TheoryData<string> names = [];
        foreach (JsonNode? one in Cases().Where(c => part is null || c![part] is not null)) names.Add(one!["name"]!.GetValue<string>());
        return names;
    }

    /// <summary>Gives the names of all cases.</summary>
    /// <returns>The names.</returns>
    public static TheoryData<string> Names() => NamesWith(null);

    /// <summary>Gives the names of the cases that say which whole notes there are.</summary>
    /// <returns>The names.</returns>
    public static TheoryData<string> WholeNames() => NamesWith("whole");

    /// <summary>Gives the names of the cases with an edit.</summary>
    /// <returns>The names.</returns>
    public static TheoryData<string> EditNames() => NamesWith("do");

    private static (JsonNode Case, RollBars Bars, List<EditNote> Notes) Opened(string name)
    {
        JsonNode one = Cases().First(c => c!["name"]!.GetValue<string>() == name)!;
        RollBars bars = one["beatsPerBar"]!.GetValue<double>();
        return (one, bars, RollTies.Read(NotesText.Parse(one["notes"]!.GetValue<string>()).Notes, bars));
    }

    private static string Written(List<EditNote> notes, RollBars bars) => NotesText.Format(RollTies.Write(notes, bars), []);

    [Theory]
    [MemberData(nameof(Names))]
    public void Notes_that_are_opened_and_not_changed_keep_their_text(string name)
    {
        (JsonNode one, RollBars bars, List<EditNote> notes) = Opened(name);
        Assert.Equal(one["notes"]!.GetValue<string>(), Written(notes, bars));
    }

    [Theory]
    [MemberData(nameof(WholeNames))]
    public void Tied_pieces_are_one_note_in_the_roll(string name)
    {
        (JsonNode one, _, List<EditNote> notes) = Opened(name);
        Assert.Equal(
            one["whole"]!.AsArray().Select(n => (n![0]!.GetValue<double>(), n[1]!.GetValue<double>(), n[2]!.GetValue<int>())),
            notes.Select(n => (n.Start, n.Length, n.Pitch)));
    }

    [Theory]
    [MemberData(nameof(EditNames))]
    public void An_edit_writes_the_same_text_in_both_rolls(string name)
    {
        (JsonNode one, RollBars bars, List<EditNote> notes) = Opened(name);
        JsonObject edit = one["do"]!.AsObject();
        double by = edit["by"]!.GetValue<double>();
        if (edit["move"] is { } move)
        {
            EditNote note = notes[move.GetValue<int>()];
            (note.Start, note.Length) = RollTies.Settle(note.Start + by, note.Length);
            note.Pitch += edit["pitch"]!.GetValue<int>();
        }
        else
        {
            EditNote note = notes[edit["resize"]!.GetValue<int>()];
            note.Length = RollTies.Settle(note.Start, note.Length + by).Length;
        }

        Assert.Equal(one["out"]!.GetValue<string>(), Written(notes, bars));
        Assert.Equal(one["out"]!.GetValue<string>(), Written(notes, bars));   // written again: the same ids
    }

    [Fact]
    public void Three_triplets_fill_a_beat_and_a_bar_exactly()
    {
        List<EditNote> notes = [];
        for (int k = 0; k < 12; k++)
        {
            (double start, double length) = RollTies.Settle(k / 3.0, notes.Count == 0 ? 1.0 / 3 : notes[^1].Length);   // as long as the last one, which is rounded
            notes.Add(new EditNote(start, length, 60, 96));
        }

        Assert.All(notes.Zip(notes.Skip(1)), pair => Assert.Equal(pair.Second.Start, Math.Round(pair.First.Start + pair.First.Length, 6)));
        Assert.Equal(4, Math.Round(notes[^1].Start + notes[^1].Length, 6));
        string text = Written(notes, 4);
        Assert.Equal(12, NotesText.Parse(text).Notes.Count);   // no splinter in bar 2
        Assert.DoesNotContain("tie", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_pieces_follow_bars_of_different_lengths()
    {
        List<RollNote> pieces = RollTies.Cut(new RollNote(1, 0, 6, 60, 96), 2, 3.5, () => 4);
        Assert.Equal(["1:2:1.5:60:96;tie=4", "2:0:3.5:60:96;tie=4", "3:0:1:60:96;tie=4"], pieces.Select(NotesText.Entry));
    }

    [Fact]
    public void A_changed_velocity_of_a_tied_note_goes_to_every_piece_and_leaves_their_own_marks()
    {
        List<EditNote> notes = RollTies.Read(NotesText.Parse("1:0:4:60:96;x=10;tie=2 2:0:1:60:96;x=70;tie=2").Notes, 4);
        notes[0].Velocity = 50;
        Assert.Equal("1:0:4:60:50;x=10;tie=2 2:0:1:60:50;x=70;tie=2", Written(notes, 4));
    }

    [Fact]
    public void A_copy_is_a_note_of_its_own_with_the_same_marks()
    {
        List<EditNote> notes = RollTies.Read(NotesText.Parse("1:0:4:60:96;pan=5;tie=0 2:0:1:60:96;pan=5;tie=0").Notes, 4);
        EditNote copy = notes[0].Copy();
        copy.Start = 8;
        notes.Add(copy);
        Assert.Equal("1:0:4:60:96;pan=5;tie=0 2:0:1:60:96;pan=5;tie=0 3:0:4:60:96;pan=5;tie=1 4:0:1:60:96;pan=5;tie=1", Written(notes, 4));
    }

    [Fact]
    public void A_tool_writes_a_note_over_the_bar_line_as_tied_pieces_and_finds_a_tied_note_to_take_out()
    {
        Assert.Equal("1:3:1:60:96;tie=0 2:0:1:60:96;tie=0", RollTools.WithNotes(string.Empty, 4, [new ToolNote(3, 2, 60, 96)]));
        Assert.Equal(string.Empty, RollTools.WithNotes("1:3:1:60:96;tie=0 2:0:1:60:96;tie=0", 4, [], [new ToolNote(3, 2, 60, 96)]));
    }

    [Theory]
    [InlineData(0, 10.5, "2 bars 2.5 beats")]
    [InlineData(0, 4, "1 bar")]
    [InlineData(2, 1, "1 beat")]
    [InlineData(0, 0.25, "0.25 beats")]
    public void The_length_beside_the_mouse(double start, double length, string expected) => Assert.Equal(expected, RollTies.LengthText(start, length, 4));
}
