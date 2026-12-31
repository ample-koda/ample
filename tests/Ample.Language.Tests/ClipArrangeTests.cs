namespace Ample.Language.Tests;

/// <summary>What clip.arrange says when something cannot stay as it was, and the list of placements the assistant gives (the texts are in spec-tests/song-edits/clip-arrange.json).</summary>
public sealed class ClipArrangeTests
{
    private const string List = "  notes 1:0:2:45:96 5:0:3:52:96 9:0:2:47:90\n";
    private const string Other = "synth other at 1 for 12 {\n  from riff.notes -> notes\n}\n\n";

    private static SongEditContext Context => new(Corpus.Spec, t => Parser.Parse(t, Corpus.Spec), () => new ParseOptions());

    private static string Song(string notes = List, string more = "", string lead = "", string head = "") =>
        "composition \"n\" { ample 4  tempo 120" + head + "  master-seed 1 }\n\nmidi-clip riff {\n" + notes + "}\n\n" + more
        + "synth lead at 1 for 4 as a, 5 for 4 as b, 9 for 4 as c {\n" + lead + "  from riff.notes -> notes\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    [Theory]
    [InlineData("", "", "", "  ppq 1000000\n", null)]
    [InlineData("", "  cutoff auto(1:200, 8:900)\n", "", "", "The curve of lead (cutoff) counts from the first clip: it now begins at bar 5.")]
    [InlineData(Other, "", "", "", "lead now plays riff through riff-clips, which has the notes on the bars of the clips.")]
    [InlineData(Other, "", "", "  ppq 480\n", "lead now plays riff-own, a copy of riff: a change in riff does not change it.")]
    [InlineData("", "", "  meter 3/4 at 5  meter 4/4 at 9", "", null)]
    public void It_says_what_changed_besides_the_clip(string more, string lead, string head, string ticks, string? says)
    {
        SongEditResult made = ClipRepeats.Without(Song(ticks + List, more, lead, head), Context, "lead", 0);
        Assert.True(made.Ok, made.Error);
        Assert.Equal(says, made.Summary);
        Assert.Contains("synth lead at 5 for 4 as b, 9 for 4 as c {", made.Text, StringComparison.Ordinal);   // the clip goes, whatever could not stay
    }

    [Theory]
    [InlineData("  meter 3/4 at 13  meter 4/4 at 17", "1 for 4 as a, 5 for 4 as b, 9 for 4 as c", 13,
        "Bar 13 has another meter than the bars this clip of lead came from, so it now plays the notes that riff has there.")]
    [InlineData("  meter 3/4  meter 4/4 at 5", "5 for 4 as a, 9 for 4 as b, 17 for 4 as c", 1, "The notes of riff count from the first clip of lead: bar 9 now plays what bar 12 played.")]
    public void A_first_clip_that_goes_to_bars_of_another_meter_says_what_plays_other_notes(string head, string places, int to, string says)
    {
        string song = Song(head: head).Replace("1 for 4 as a, 5 for 4 as b, 9 for 4 as c", places, StringComparison.Ordinal);
        Part[] parts = [.. Context.Parse(song).Blocks.First(b => b.Name == "lead").Parts];
        SongEditResult made = ClipRepeats.Arrange(song, Context, "lead", [new(0, to, 4, true), new(1, parts[1].At, 4), new(2, parts[2].At, 4)]);
        Assert.True(made.Ok, made.Error);
        Assert.Equal(says, made.Summary);
    }

    [Fact]
    public void Notes_that_an_instrument_without_clips_plays_say_that_other_notes_can_sound()
    {
        string song = Song().Replace("midi-clip riff {", "midi-clip riff at 1 for 4, 5 for 8 {", StringComparison.Ordinal)
            .Replace(" at 1 for 4 as a, 5 for 4 as b, 9 for 4 as c", string.Empty, StringComparison.Ordinal);
        SongEditResult made = ClipRepeats.Without(song, Context, "riff", 0);
        Assert.Equal("lead plays riff from its own first clip, so other notes can sound now.", made.Summary);
        Assert.Contains("midi-clip riff at 5 for 8 {", made.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("filter tone {\n  cutoff auto(1:200, 8:900)\n  from lead.audio -> audio\n}\n", "The curve of tone (cutoff) counts from the first clip: it now begins at bar 5.")]
    [InlineData("", "The curve of lead (filter.cutoff) counts from the first clip: it now begins at bar 5.")]
    public void A_curve_behind_the_line_or_in_a_section_is_told(string effect, string says)
    {
        string song = Song(lead: effect.Length > 0 ? "" : "  filter { cutoff auto(1:200, 8:900) }\n") + "\n" + effect;
        Assert.Equal(says, ClipRepeats.Without(song, Context, "lead", 0).Summary);
    }

    [Fact]
    public void The_effects_behind_two_instruments_are_both_told()
    {
        string Tone(string name) => $"\nfilter {name}-tone {{\n  cutoff auto(1:200, 8:900)\n  from {name}.audio -> audio\n}}\n";
        string placed = " at 1 for 4, 5 for 4, 9 for 4 {";
        string song = Song(more: Other.Replace(" at 1 for 12 {", placed, StringComparison.Ordinal)).Replace("midi-clip riff {", "midi-clip riff" + placed, StringComparison.Ordinal)
            .Replace(" as a", "", StringComparison.Ordinal).Replace(" as b", "", StringComparison.Ordinal).Replace(" as c", "", StringComparison.Ordinal) + Tone("lead") + Tone("other");
        string? says = ClipRepeats.Without(song, Context, "riff", 0).Summary;
        Assert.Contains("The curve of lead-tone (cutoff)", says, StringComparison.Ordinal);
        Assert.Contains("The curve of other-tone (cutoff)", says, StringComparison.Ordinal);
    }

    [Fact]
    public void Notes_that_choke_a_sampler_are_told()
    {
        string song = Song(more: "midi-clip stop {\n" + List + "}\n\n").Replace("synth lead", "sampler lead", StringComparison.Ordinal)
            .Replace("  from riff.notes -> notes\n", "  from riff.notes -> notes\n  from stop.notes -> choke\n", StringComparison.Ordinal);
        Assert.Equal("The notes of stop count from the first clip of lead: bar 5 now plays what bar 1 played.", ClipRepeats.Without(song, Context, "lead", 0).Summary);
    }

    [Fact]
    public void An_instrument_with_its_own_notes_says_what_it_plays_now()
    {
        string song = "composition \"n\" { ample 4  tempo 120  master-seed 1 }\n\nimport-audio beat at 1 for 4, 5 for 4 {\n  file beat.wav\n}\n\nmaster out {\n  from beat.audio -> audio\n}\n";
        Assert.Equal("beat counts from its first clip: bar 5 now plays what bar 1 played.", ClipRepeats.Without(song, Context, "beat", 0).Summary);
    }

    [Fact]
    public void The_sentences_of_two_blocks_are_both_told()
    {
        string song = Song(lead: "  cutoff auto(1:200, 8:900)\n") + "\nsynth pad at 1 for 4, 5 for 4 {\n  cutoff auto(1:200, 8:900)\n}\n";
        System.Text.Json.JsonElement Op(string text) => System.Text.Json.JsonDocument.Parse(text).RootElement;
        SongEditResult made = SongEdits.RunAll(
            song,
            [Op("""{"type":"clip.arrange","block":"lead","clips":[{"clip":1,"at":5,"bars":4}]}"""), Op("""{"type":"clip.arrange","block":"pad","clips":[{"clip":1,"at":5,"bars":4}]}""")],
            Context);
        Assert.True(made.Ok, made.Error);
        Assert.Contains("The curve of lead", made.Summary, StringComparison.Ordinal);
        Assert.Contains("The curve of pad", made.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void A_list_of_placements_that_leaves_the_first_one_out_is_the_same_edit()
    {
        string song = Song();
        Part b = new(5, 4, "b"), c = new(9, 4, "c");
        Assert.Equal(ClipRepeats.Without(song, Context, "lead", 0).Text, ClipRepeats.Rearrange(song, Context, "lead", [b, c])?.Text);
        // the first one behind the others, or a bar later
        Assert.Equal(ClipRepeats.Arrange(song, Context, "lead", [new(0, 13, 4, true), new(1, 5, 4), new(2, 9, 4)]).Text, ClipRepeats.Rearrange(song, Context, "lead", [b, c, new(13, 4, "a")])?.Text);
        Assert.Equal(ClipRepeats.Arrange(song, Context, "lead", [new(0, 2, 3), new(1, 5, 4), new(2, 9, 4)]).Text, ClipRepeats.Rearrange(song, Context, "lead", [new(2, 3, "a"), b, c])?.Text);
        // the first stays the first, or it is another list: written as it is given
        Assert.Null(ClipRepeats.Rearrange(song, Context, "lead", [new(1, 4, "a"), c]));
        Assert.Null(ClipRepeats.Rearrange(song, Context, "lead", [new(20, 2, "x"), new(30, 2, "y")]));
        Assert.Null(ClipRepeats.Rearrange(song, Context, "lead", [new(3, 1, "a"), new(4, 1, "z"), b, c]));
    }

    [Fact]
    public void A_list_of_parts_can_say_which_one_moved_and_can_have_a_new_one_in_front()
    {
        string song = Song();
        Part a = new(1, 4, "a"), b = new(5, 4, "b"), c = new(9, 4, "c");
        string moved = ClipRepeats.Arrange(song, Context, "lead", [new(0, 1, 4), new(1, 13, 4, true), new(2, 9, 4)]).Text!;
        Assert.NotEqual(song.Replace("5 for 4 as b, 9 for 4 as c", "9 for 4 as c, 13 for 4 as b", StringComparison.Ordinal), moved);
        Assert.Equal(moved, ClipRepeats.Rearrange(song, Context, "lead", [a, b with { At = 13 }, c], new HashSet<int> { 1 })?.Text);
        Assert.Null(ClipRepeats.Rearrange(song, Context, "lead", [a, b with { At = 13 }, c]));   // it does not say so: the placement is written as it is

        string later = song.Replace("1 for 4 as a, ", string.Empty, StringComparison.Ordinal);
        Assert.Equal(ClipEdits.Add(later, Context, "lead", 1, 4).Text, ClipRepeats.Rearrange(later, Context, "lead", [new(1, 4, ""), b, c])?.Text);
    }

    [Theory]
    [InlineData(" at 1 for 12", 13, "riff at bar 13 is not heard: lead ends at bar 12.")]
    [InlineData(" at 1 for 14", 13, null)]
    [InlineData("", 13, null)]
    [InlineData(" at 1 for 12", 11, null)]   // a part of it is heard
    [InlineData(" at 3 for 12", 13, "riff at bar 13 is not heard: lead ends at bar 14.")]   // the notes count from the first clip of each
    public void A_clip_of_the_notes_that_goes_past_the_end_of_the_instrument_is_told(string lead, int to, string? says)
    {
        string song = Placed(lead);
        Assert.Equal(says, ClipRepeats.Arrange(song, Context, "riff", [new(0, 1, 4), new(1, to, 4, true), new(2, 9, 2)]).Summary);
        SongEditResult added = ClipEdits.Add(song, Context, "riff", to, 4);
        Assert.Equal(says, added.Summary);
    }

    [Fact]
    public void A_clip_that_was_not_heard_already_is_not_told()
    {
        string song = Placed(" at 1 for 8");   // the third clip is past the end of lead
        Assert.Null(ClipRepeats.Arrange(song, Context, "riff", [new(0, 1, 4), new(1, 5, 4), new(2, 13, 2, true)]).Summary);
        Assert.Null(ClipRepeats.Arrange(song, Context, "riff", [new(0, 1, 4), new(1, 5, 3), new(2, 9, 2)]).Summary);
        // the instrument that plays longest counts, and a note effect in between lets through what it has clips for
        string two = song + "\nsynth long at 1 for 16 {\n  from riff.notes -> notes\n}\n";
        Assert.Null(ClipRepeats.Arrange(two, Context, "riff", [new(0, 1, 4), new(1, 13, 4, true), new(2, 9, 2)]).Summary);
        string between = Placed(" at 1 for 16").Replace("from riff.notes", "from up.notes", StringComparison.Ordinal)
            + "\ntranspose up at 1 for 12 {\n  semitones 12\n  from riff.notes -> notes\n}\n";
        Assert.Equal("riff at bar 13 is not heard: up ends at bar 12.", ClipRepeats.Arrange(between, Context, "riff", [new(0, 1, 4), new(1, 13, 4, true), new(2, 9, 2)]).Summary);
    }

    [Fact]
    public void What_a_moved_clip_loses_under_another_one_is_told()
    {
        string song = Song().Replace("9:0:2:47:90", "7:0:2:50:90 9:0:2:47:90", StringComparison.Ordinal);
        SongEditResult made = ClipRepeats.Arrange(song, Context, "lead", [new(0, 1, 4), new(1, 7, 4, true), new(2, 9, 4)]);
        Assert.Equal("Bars 9 to 10 of b lie under c and are gone.", made.Summary);   // the note of bar 7 was there; what is left plays on
        Assert.Contains("notes 1:0:2:45:96 7:0:3:52:96 9:0:2:47:90\n", made.Text, StringComparison.Ordinal);
        Assert.Null(ClipRepeats.Arrange(song, Context, "lead", [new(0, 1, 4), new(1, 6, 4, true), new(2, 9, 4)]).Summary);   // no note in bar 8
        string bare = song.Replace(" as a", "", StringComparison.Ordinal).Replace(" as b", "", StringComparison.Ordinal).Replace(" as c", "", StringComparison.Ordinal);
        Assert.Equal(
            "Bars 9 to 10 of the clip that was at bar 5 lie under the clip at bar 9 and are gone.",
            ClipRepeats.Arrange(bare, Context, "lead", [new(0, 1, 4), new(1, 7, 4, true), new(2, 9, 4)]).Summary);
    }

    [Fact]
    public void Parts_that_moved_while_one_is_left_out_are_found_or_refused()
    {
        string song = Song();
        Part b = new(5, 4, "b"), c = new(9, 4, "c");
        HashSet<int> both = [0, 1];
        string wanted = ClipRepeats.Arrange(song, Context, "lead", [new(1, 13, 4, true), new(2, 20, 4, true)]).Text!;
        Assert.Equal(wanted, ClipRepeats.Rearrange(song, Context, "lead", [b with { At = 13 }, c with { At = 20 }], both)?.Text);
        SongEditResult? unknown = ClipRepeats.Rearrange(song, Context, "lead", [new(13, 4, ""), new(20, 4, "")], both);
        Assert.False(unknown!.Ok);
        Assert.Contains("name", unknown.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3, "Bars 1 to 2 of a are gone.")]
    [InlineData(2, "Bar 1 of a is gone.")]
    public void The_notes_that_are_cut_off_at_the_start_of_the_first_clip_are_told_where_they_cannot_be_hidden(int at, string says)
    {
        // a clip whose meter changes further on does not hide its bars
        string song = Song(head: "  meter 3/4 at 30");
        Assert.Null(ClipRepeats.Arrange(Song(), Context, "lead", [new(0, at, 5 - at), new(1, 5, 4), new(2, 9, 4)]).Summary);
        Assert.Equal(says, ClipRepeats.Arrange(song, Context, "lead", [new(0, at, 5 - at), new(1, 5, 4), new(2, 9, 4)]).Summary);
        // no note there, a later clip (its notes stay in the text) and a clip that is taken away: nothing to say
        string later = song.Replace("1:0:2:45:96", "4:0:2:45:96", StringComparison.Ordinal);
        Assert.Null(ClipRepeats.Arrange(later, Context, "lead", [new(0, at, 5 - at), new(1, 5, 4), new(2, 9, 4)]).Summary);
        Assert.Null(ClipRepeats.Arrange(song, Context, "lead", [new(0, 1, 4), new(1, 5 + at, 4 - at), new(2, 9, 4)]).Summary);
        Assert.Null(ClipRepeats.Without(song, Context, "lead", 0).Summary);
    }

    private static string Placed(string lead) => Song().Replace("midi-clip riff {", "midi-clip riff at 1 for 4, 5 for 4, 9 for 2 {", StringComparison.Ordinal)
        .Replace(" at 1 for 4 as a, 5 for 4 as b, 9 for 4 as c", lead, StringComparison.Ordinal);

    // a pipeline over more than one line is written out with the notes it makes, so the edit reads the MIDI file of the project
    [Fact]
    public void A_pipeline_that_reads_a_midi_file_is_written_out_with_the_options_of_the_host()
    {
        ParseOptions Options() => new()
        {
            MidiSource = _ => new PipeValue
            {
                Events = [.. Enumerable.Range(0, 12).Select(i => new PipeNote(i * NotePipeline.Bar, NotePipeline.Beat, 60 + i, 100, string.Empty, string.Empty))],
                Span = 12 * NotePipeline.Bar,
            },
        };
        SongEditContext context = new(Corpus.Spec, t => Parser.Parse(t, Corpus.Spec, Options()), Options);
        string song = Song("  ppq 480\n  notes src.notes\n    |> transpose(+1)\n", "midi src {\n  file song.mid\n}\n\n");

        SongEditResult made = ClipRepeats.Without(song, context, "lead", 0);

        Assert.True(made.Ok, made.Error);
        Assert.StartsWith("The notes of riff are written out as a list", made.Summary, StringComparison.Ordinal);
        string notes = context.Parse(made.Text!).Blocks.First(b => b.Name == "riff").Parameters.Single(p => p.Name == "notes").Value;
        Assert.StartsWith("1:0:1:65:100 2:0:1:66:100 ", notes, StringComparison.Ordinal);   // what bar 5 played is in bar 1 now
    }
}
