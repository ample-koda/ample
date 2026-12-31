using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>From ample 4 a note of a midi-clip may end after its bar: it is read as the tied pieces that say the same (the table is shared with the web).</summary>
public class OverBarNotesTests
{
    private const string Long = "1:3:2:60:100", Pair = "1:3:1:60:100;tie=0 2:0:1:60:100;tie=0";

    public static TheoryData<string> Rows()
    {
        TheoryData<string> rows = [];
        foreach (JsonElement row in Table()) rows.Add(row.GetProperty("id").GetString()!);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void A_note_over_its_bar_is_its_tied_pieces(string id)
    {
        JsonElement row = Table().Single(r => r.GetProperty("id").GetString() == id);
        JsonElement[] meter = [.. row.GetProperty("meter").EnumerateArray()];
        double first = meter[0][1].GetDouble();
        ClipBars bars = ClipBars.Of(first);
        if (meter.Length > 1)
        {
            string later = $"meter {meter[1][1].GetInt32()}/4 at {meter[1][0].GetInt32()}";
            bars = ClipBars.Of(Parser.Parse(Song(4, Long).Replace("master-seed 1", "master-seed 1  " + later, StringComparison.Ordinal), Corpus.Spec).Project, 1);
            Assert.False(bars.Same);
        }

        int ppq = row.GetProperty("ppq").GetInt32();
        string? tied = OverBarNotes.Tied(row.GetProperty("notes").GetString()!, ppq, bars);
        Assert.Equal(row.GetProperty("tied").GetString(), tied);
        if (tied is not null) Assert.True(StructuredMidiNotes.TryParse(tied, ppq, out _, bars));   // every piece is a note inside its bar
    }

    [Theory]
    [InlineData("notes " + Long)]
    [InlineData("notes \"" + Long + "\"")]
    [InlineData("notes {\n    note C4  at 1:3  len 2  vel 100\n  }")]
    [InlineData("notes {\n    note {\n      bar 1\n      start 3\n      length 2\n      pitch 60\n      velocity 100\n    }\n  }")]
    public void Every_way_to_write_the_notes_reads_it(string written)
    {
        AmpleDocument doc = Parser.Parse(Clip(4, written), Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(Pair, Notes(doc).Value.Trim('"'));
    }

    [Fact]
    public void The_song_keeps_its_text()
    {
        Parameter notes = Notes(Parser.Parse(Song(4, Long), Corpus.Spec));
        Assert.Equal(Long, notes.Source);
        Assert.Equal(Song(4, Long), Formatter.Format(Song(4, Long), Corpus.Spec));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void An_older_song_keeps_the_error_and_the_hint_names_ample_4(int version)
    {
        AmpleDocument doc = Parser.Parse(Song(version, "1:0:1:60:100 " + Long), Corpus.Spec);
        Diagnostic error = Assert.Single(doc.Diagnostics, d => d.Code == "AMP2012");
        Assert.Contains("each note must fit within one bar", error.Message, StringComparison.Ordinal);
        Assert.Contains("Entry 2 is not such a note: " + Long, error.Message, StringComparison.Ordinal);
        Assert.Equal("From ample 4 a note may end after its bar. In this version, write it as tied pieces: " + Pair, error.Hint);
        Assert.Equal("1:0:1:60:100 " + Long, Notes(doc).Value);
    }

    [Fact]
    public void In_ample_4_the_error_names_the_wrong_entry_and_not_the_long_note()
    {
        Diagnostic error = Assert.Single(Parser.Parse(Song(4, Long + " 1:4:1:60:100"), Corpus.Spec).Diagnostics, d => d.Code == "AMP2012");
        Assert.Contains("each note must start within its bar", error.Message, StringComparison.Ordinal);
        Assert.Contains("Entry 2 is not such a note: 1:4:1:60:100.", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ample 4", error.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void A_clip_inside_a_song_with_later_meters_counts_from_its_own_bar()
    {
        string song = "composition \"x\" { ample 4  tempo 120  master-seed 1  meter 3/4 at 3 }\nmidi-clip c at 2 for 3 {\n  notes 1:3:5:60:100\n}\n";
        Assert.Equal("1:3:1:60:100;tie=0 2:0:3:60:100;tie=0 3:0:1:60:100;tie=0", Notes(Parser.Parse(song, Corpus.Spec)).Value);
    }

    [Theory]
    [InlineData("2:3:4:60:100", "The note 2:3:4:60:100 goes on after the end of this block, which is 2 bars long: it stops there.")]
    [InlineData("2:3:4:60:100 5:0:6:60:100", "A note at bar 5 is outside this block, which is 2 bars long;")]   // the bar where it is written, not that of its last piece
    [InlineData("1:0:1:60:100 4:0:1:60:100", "A note at bar 4 is outside this block, which is 2 bars long;")]
    [InlineData("1:3:2:60:100", null)]
    public void A_long_note_past_the_block_is_named_as_it_is_written(string notes, string? message)
    {
        string? said = Parser.Parse(Song(4, notes), Corpus.Spec).Diagnostics.SingleOrDefault(d => d.Code == "AMP2264")?.Message;
        if (message is null) Assert.Null(said);
        else if (message.EndsWith('.')) Assert.Equal(message, said);
        else Assert.StartsWith(message, said, StringComparison.Ordinal);
    }

    /// <summary>A clip that is split (two placements) or stops before the note does keeps every piece: the build drops what lies after the last bar, as for a tied note.</summary>
    [Theory]
    [InlineData("at 1 for 1, 2 for 1")]
    [InlineData("at 1 for 1, 5 for 1")]
    [InlineData("at 1 for 1")]
    public void A_split_or_short_clip_reads_the_tied_pieces(string places)
    {
        string song = Song(4, Long).Replace("at 1 for 2", places, StringComparison.Ordinal);
        Assert.Equal(Pair, Notes(Parser.Parse(song, Corpus.Spec)).Value);
    }

    [Fact]
    public void The_notes_of_a_chain_know_the_note_of_the_song_they_come_from()
    {
        string song = Song(4, Long + " 2:2:1:64:100") + "\nmidi-clip d at 1 for 2 {\n  notes c.notes |> transpose(+12)\n}\n";
        var made = NoteBake.Origins(song, Corpus.Spec, "d", new ParseOptions());
        Assert.Equal([(72, 0), (76, 1)], made.Select(n => (n.Pitch, n.Origin!.Index)));
        Assert.All(made, n => Assert.Equal("c", n.Origin!.Source));
    }

    /// <summary>The exception: a clip that begins again in shorter bars gives a chain its pieces, each cut at the end of its bar there as the build cuts it.</summary>
    [Theory]
    [InlineData(Long)]
    [InlineData(Pair)]
    public void A_clip_that_begins_again_in_shorter_bars_gives_a_chain_its_pieces(string notes)
    {
        string song = "composition \"x\" { ample 4  tempo 120  master-seed 1  meter 3/4 at 3 }\n\n"
            + "midi-clip c at 1 for 2, 3 for 2 {\n  placements restart\n  notes " + notes + "\n}\n\nmidi-clip d at 1 for 4 {\n  notes c.notes |> transpose(+0)\n}\n";
        // bar 3 is beat 8 and has three beats: the piece on beat 3 has no place there, the piece on the first beat of the next bar has (beat 11)
        IReadOnlyList<(long At, long Len, int Pitch, NoteOrigin? Origin)> made = NoteBake.Origins(song, Corpus.Spec, "d", new ParseOptions());
        Assert.Equal([(3L, 1L), (4L, 1L), (11L, 1L)], made.Select(n => (n.At / 1_000_000, n.Len / 1_000_000)));
    }

    /// <summary>A step takes a note over a bar line as one note: humanize moves it once, a repeat and a merge give every one its own tie.</summary>
    [Theory]
    [InlineData("c.notes |> repeat(2)", "60@3+2 60@11+2")]
    [InlineData("c.notes |> merge(e.notes)", "60@3+2 72@2+4")]
    [InlineData("c.notes |> transpose(+2)", "62@3+2")]
    public void A_step_takes_a_long_note_as_one_note(string chain, string expected)
    {
        IReadOnlyList<(long At, long Len, int Pitch, NoteOrigin? Origin)> made = Made(chain, out string text);
        Assert.Equal(expected, string.Join(' ', made.Select(n => $"{n.Pitch}@{n.At / 1_000_000m:0.###}+{n.Len / 1_000_000m:0.###}")));
        string[][] ties = [.. text.Split(' ').GroupBy(e => e[e.IndexOf(';', StringComparison.Ordinal)..]).Select(g => g.ToArray())];
        Assert.Equal(made.Count, ties.Length);   // no two notes have the same tie
        Assert.All(ties, t => Assert.Equal(2, t.Length));
    }

    [Fact]
    public void Humanize_gives_a_long_note_one_velocity()
    {
        (long At, long Len, int Pitch, NoteOrigin? Origin) note = Assert.Single(Made("c.notes |> humanize(velocity=15, seed=4)", out string text));
        Assert.Equal(60, note.Pitch);
        Assert.Single(text.Split(' ').Select(e => e.Split(':', ';')[4]).Distinct());
    }

    private static IReadOnlyList<(long At, long Len, int Pitch, NoteOrigin? Origin)> Made(string chain, out string text)
    {
        string song = Song(4, Long) + "\nmidi-clip e at 1 for 2 {\n  notes 1:2:4:72:100\n}\n\nmidi-clip d at 1 for 4 {\n  notes " + chain + "\n}\n";
        text = NoteBake.Made(song, Corpus.Spec, "d", new ParseOptions())!.Value.Text;
        return NoteBake.Origins(song, Corpus.Spec, "d", new ParseOptions());
    }

    private static Parameter Notes(AmpleDocument doc) => doc.Blocks.Single(b => b.Name == "c").Parameters.Single(p => p.Name == "notes");

    private static string Song(int version, string notes) => Clip(version, "notes " + notes);

    private static string Clip(int version, string notes) =>
        $"composition \"x\" {{ ample {version}  tempo 120  master-seed 1 }}\n\nmidi-clip c at 1 for 2 {{\n  {notes}\n}}\n";

    private static List<JsonElement> Table()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "over-bar-notes", "cases.json")));
        return [.. doc.RootElement.GetProperty("rows").EnumerateArray().Select(e => e.Clone())];
    }
}
