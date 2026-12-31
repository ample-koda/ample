using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>An edge at the start of a line that is dragged only hides and shows bars (<see cref="ClipWindow"/>): what is heard is what was heard there,
/// and drawn back the text is the old one.</summary>
public sealed class ClipWindowArrangeTests
{
    private const string List = "  notes 1:0:2:45:96 2:3:1:40:90;tie=1 3:0:2:40:90;tie=1 3:2:1:48:80 4:1:1:49:80 5:0:3:52:96 6:0:2:43:70 9:0:2:47:90 11:1:1:40:90\n";
    private const string Other = "\nsynth other at 1 for 12 {\n  wave sine\n  from riff.notes -> notes\n}\n";

    /// <summary>How the notes are written, the header of the clip and what else is in the song.</summary>
    public static TheoryData<string, string, string> Kinds => new()
    {
        { List, "", "" },
        { List + "  bars 12\n", "", "" },
        { List, "at 1 for 12 ", "" },
        { List, "at 1 for 4 as x, 5 for 8 ", "" },
        { "  melody \"a2:4 f2:4 c3:2 e3:2 e3:4 g2:4 d3:2 r:2 r:4 b2:4 a3:4 e2:2 r:2 r:4\"\n  bars 12\n", "", "" },
        { "  melody \"a2:4 f2:4 c3:2 e3:2\"\n  loop on\n  bars 12\n", "", "" },
        { "  chords Am F C G Em\n  bars 12\n", "", "" },
        { "  notes tune.notes |> transpose(2)\n  bars 12\n", "", "\nmidi-clip tune {\n" + List + "}\n" },
        { "  ppq 480\n  bars 12\n  notes 1:0:960:45:96 2:0:960:41:90 3:480:240:42:90 5:0:960:52:96 9:0:960:47:90\n", "", "" },
        { List, "", Other },
        { List + "  bars 12\n", "", Other },
        { List, "at 1 for 12 ", Other },
        { "  ppq 480\n  bars 12\n  notes 1:0:960:45:96 2:0:960:41:90 3:480:240:42:90 5:0:960:52:96 9:0:960:47:90\n", "", Other },
    };

    private static string Song(string notes, string clip, string more) =>
        "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip riff " + clip + "{\n" + notes + "}\n" + more + "\n"
        + "synth lead at 1 for 4 as a, 5 for 4 as b, 9 for 4 as c {\n  wave saw\n  from riff.notes -> notes\n}\n\n"
        + "mixer mix {\n  from lead.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static SongEditResult Edge(string song, int at)
    {
        SongEditResult made = ClipRepeats.Arrange(song, ClipPasteSoundTests.Context, "lead", [new(0, at, 5 - at), new(1, 5, 4), new(2, 9, 4)]);
        Assert.True(made.Ok, made.Error);
        Assert.DoesNotContain(ClipPasteSoundTests.Context.Parse(made.Text!).Diagnostics, d => d.Severity == Severity.Error);
        return made;
    }

    // the notes that a block plays, each on its bar of the song
    private static async Task<string[]> Heard(string song, string player, int from = 1)
    {
        BlockNode node = ClipPasteSoundTests.Context.Parse(song).Blocks.First(b => b.Name == player);
        int first = node.Parts.Min(p => p.At);
        return
        [
            .. (await ClipPlacementTests.Rendered(song, node.Froms[0].Block)).Select(n => (Bar: n.Bar + first - 1, n.Tie, After: n.Text[(n.Text.IndexOf(':', StringComparison.Ordinal) + 1)..]))
                .Where(n => n.Bar >= from && node.Parts.Any(p => n.Bar >= p.At && n.Bar < p.At + p.Length))
                .Where(n => !(n.Tie && n.Bar == from && n.After.StartsWith("0:", StringComparison.Ordinal)))   // what began before the edge
                .Select(n => $"{n.Bar}:{n.After}").Order(StringComparer.Ordinal),
        ];
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task The_bars_are_hidden_and_come_back(string notes, string clip, string more)
    {
        string song = Song(notes, clip, more), now = song;
        bool shared = more == Other;
        string[] other = shared ? await Heard(song, "other") : [];
        foreach (int at in new[] { 3, 4, 2, 3, 1 })
        {
            now = Edge(now, at).Text!;
            Assert.Equal(await Heard(song, "lead", at), await Heard(now, "lead", at));
            if (shared) Assert.Equal(other, await Heard(now, "other"));
            if (!shared) Assert.Equal(at > 1, now.Contains($"  offset {ClipWindow.Text(at - 1)}\n", StringComparison.Ordinal));
        }

        if (!shared) Assert.Equal(song, now);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Another_edit_of_a_line_that_hides_bars_leaves_the_others_as_they_are(string notes, string clip, string more)
    {
        string song = Edge(Song(notes, clip, more), 3).Text!;
        (ClipBarsWish[] Clips, int[] Same)[] edits =
        [
            ([new(0, 3, 2), new(1, 5, 4), new(2, 13, 4, true)], [3, 4, 5, 6, 7, 8]),       // the last one moves
            ([new(1, 5, 4), new(2, 9, 4)], [5, 6, 7, 8, 9, 10, 11, 12]),                    // the one that hides bars goes
            ([new(0, 13, 2, true), new(1, 5, 4), new(2, 9, 4)], [5, 6, 7, 8, 9, 10, 11, 12]),   // and is moved behind the others
            ([new(0, 2, 2, true), new(1, 5, 4), new(2, 9, 4)], [5, 6, 7, 8, 9, 10, 11, 12]),    // and a bar earlier
            ([new(0, 3, 2), new(1, 6, 3), new(2, 9, 4)], [3, 4, 6, 7, 8, 9, 10, 11, 12]),       // the edge of a later one
        ];
        string[] was = await Heard(song, "lead");
        foreach ((ClipBarsWish[] clips, int[] same) in edits)
        {
            SongEditResult made = ClipRepeats.Arrange(song, ClipPasteSoundTests.Context, "lead", clips);
            Assert.True(made.Ok, made.Error);
            string[] now = await Heard(made.Text!, "lead");
            bool In(string note) => same.Contains(int.Parse(note[..note.IndexOf(':', StringComparison.Ordinal)], System.Globalization.CultureInfo.InvariantCulture));
            Assert.True(was.Where(In).SequenceEqual(now.Where(In)), $"{string.Join(' ', was.Where(In))}\n{string.Join(' ', now.Where(In))}\n{song}\n{made.Text}\n{made.Summary}");
        }
    }

    [Fact]
    public void A_clip_of_notes_that_nobody_plays_hides_its_bars_too()
    {
        string song = $"composition \"t\" {{ ample 4  tempo 120  master-seed 1 }}\n\nmidi-clip riff at 1 for 4 {{\n{List}}}\n";
        string cut = ClipRepeats.Arrange(song, ClipPasteSoundTests.Context, "riff", [new(0, 3, 2)]).Text!;
        Assert.Contains("  offset -2bars\n", cut, StringComparison.Ordinal);
        Assert.Equal(song, ClipRepeats.Arrange(cut, ClipPasteSoundTests.Context, "riff", [new(0, 1, 4)]).Text);
    }

    [Theory]
    [InlineData("  notes 1:0:2:45:96 2:3:1:40:90 3:0:1:41:90 4:1:1:49:80 5:0:3:52:96\n", false)]   // a list: the copy gets notes of its own
    [InlineData("  melody \"a2:4 f2:4 c3:2 e3:2 e3:4 g2:4\"\n  bars 5\n", false)]
    [InlineData("  notes 1:0:2:45:96 2:3:1:40:90 3:0:1:41:90 4:1:1:49:80 5:0:3:52:96\n", true)]
    public async Task A_copy_of_a_clip_that_hides_bars_plays_what_is_heard_and_leaves_the_others(string notes, bool paste)
    {
        const string rest = "\nsynth lead at 1 for 5 {\n  wave saw\n  from riff.notes -> notes\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
        string song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip riff {\n" + notes + "}\n" + rest;
        SongEditResult edge = ClipRepeats.Arrange(song, ClipPasteSoundTests.Context, "lead", [new(0, 3, 3)]);
        Assert.True(edge.Ok, edge.Error);
        string cut = edge.Text!;
        SongEditResult made = paste ? ClipEdits.Paste(cut, ClipPasteSoundTests.Context, "lead", 9, cut, 0, cut: true) : ClipRepeats.Repeat(cut, ClipPasteSoundTests.Context, "lead", 9);
        Assert.True(made.Ok, made.Error);
        string[] was = await Heard(cut, "lead"), now = await Heard(made.Text!, "lead");
        Assert.NotEmpty(was);
        Assert.Equal(was.Concat(was.Select(n => Later(n, 6))).Order(StringComparer.Ordinal), now);
    }

    private static string Later(string note, int bars)
    {
        string[] parts = note.Split(':', 2);
        return $"{int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) + bars}:{parts[1]}";
    }

    [Fact]
    public void The_bars_that_a_clip_loses_when_it_goes_behind_another_are_told()
    {
        string cut = Edge(Song(List, "", ""), 3).Text!;
        string? says = ClipRepeats.Arrange(cut, ClipPasteSoundTests.Context, "lead", [new(0, 13, 2, true), new(1, 5, 4), new(2, 9, 4)]).Summary;
        Assert.Equal("The bars that a hid at its start are gone.", says);
    }
}
