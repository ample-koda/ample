using System.Text.Json.Nodes;

namespace Ample.Language.Tests;

/// <summary>The bend of a note over a bar line (<see cref="TiedBends"/>), from the cases the web reads too (web/lib/test/tied-bends.test.mjs).</summary>
public sealed class TiedBendsTests
{
    private const string Tied = "midi-clip c at 1 for 2 {\n  notes \"1:2:2:60:96;bend=200;tie=0 2:0:2:60:96;bend=200;tie=0\"\n}\n";

    private static AmpleDocument Song(int version, string blocks) =>
        Parser.Parse($"composition \"t\" {{ ample {version}  tempo 120  master-seed 1 }}\n\n" + blocks, Corpus.Spec);

    [Fact]
    public void Every_piece_plays_its_own_part_of_one_bend()
    {
        string file = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "tied-bends.json");
        foreach (JsonNode? one in JsonNode.Parse(File.ReadAllText(file))!["cases"]!.AsArray())
        {
            ClipBars bars = ClipBars.Of(one!["bars"]!.GetValue<double>());
            Assert.True(StructuredMidiNotes.TryParse(one["notes"]!.GetValue<string>(), 1_000_000, out IReadOnlyList<StructuredMidiNote> notes, bars));
            IReadOnlyDictionary<StructuredMidiNote, (decimal From, decimal To)> parts = TiedBends.Parts(notes, bars.Start);
            Assert.Equal(
                one["parts"]!.AsArray().Select(p => p is null ? "alone" : $"{p[0]!.GetValue<decimal>():0.#########} {p[1]!.GetValue<decimal>():0.#########}"),
                notes.Select(n => parts.TryGetValue(n, out (decimal From, decimal To) part) ? $"{part.From:0.#########} {part.To:0.#########}" : "alone"));
        }
    }

    [Theory]
    [InlineData(3, "", false)]
    [InlineData(4, "", true)]
    [InlineData(3, "  bends joined\n", true)]
    [InlineData(4, "  bends ample-legacy-v0.3.1  # as it was\n", false)]
    public void The_line_of_the_block_decides_and_else_its_version(int version, string line, bool joined)
    {
        BlockNode clip = Song(version, Tied.Replace("}\n", line + "}\n", StringComparison.Ordinal)).Blocks[0];
        Assert.Equal(joined, TiedBends.Joins(clip, version));
    }

    [Theory]
    [InlineData("1:0:4:60:96;bend=200;tie=0 2:0:1:60:96;bend=200;tie=0", true)]
    [InlineData("1:0:4:60:96:0:0:33:7;bend=200 2:0:1:60:96:0:0:33:7;bend=200", true)]
    [InlineData("1:0:4:60:96;tie=0 2:0:1:60:96;tie=0 3:0:1:60:96;bend=200", false)]
    public void A_tied_bend_is_seen_in_both_ways_to_write_a_tie(string notes, bool seen) =>
        Assert.Equal(seen, TiedBends.MayHave(Song(3, $"midi-clip c at 1 for 3 {{\n  notes \"{notes}\"\n}}\n").Blocks[0]));

    [Theory]
    [InlineData("4/4", "1:0:1:60:96;bend=200", false)]
    [InlineData("3/4", "1:0:1:60:96;bend=200", true)]
    [InlineData("7/8", "1:0:1:60:96;bend=200", true)]
    [InlineData("3/4", "1:0:1:60:96", false)]
    public void Outside_4_4_a_clip_with_any_bend_keeps_the_old_place(string meter, string notes, bool word)
    {
        string song = $"composition \"t\" {{ ample 3  tempo 120  meter {meter}  master-seed 1 }}\n\nmidi-clip c at 1 for 1 {{\n  notes \"{notes}\"\n}}\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        BlockNode kept = TiedBends.KeepLegacy(doc.Blocks[0], SongFacts.Of(doc.Project, doc.Blocks));
        Assert.Equal(word, kept.Parameters.Any(p => p.Name == TiedBends.Parameter));
    }

    [Fact]
    public void A_host_that_reads_the_file_of_a_sequencer_decides_and_else_the_old_sound_stays()
    {
        AmpleDocument song = Song(3, "sequencer s at 1 for 2 {\n  file sequences/a.ampleseq\n}\n");
        SongFacts facts = SongFacts.Of(song.Project, song.Blocks);
        bool Old(SongFacts with) => TiedBends.KeepLegacy(song.Blocks[0], with).Parameters.Any(p => p.Name == TiedBends.Parameter);
        Assert.True(Old(facts));
        Assert.True(Old(facts with { SequenceBends = new((_, _) => null, (_, _) => null) }));   // missing or not readable
        Assert.True(Old(facts with { SequenceBends = new((_, _) => true, (_, _) => true) }));
        Assert.False(Old(facts with { SequenceBends = new((_, _) => false, (_, _) => false) }));
    }

    [Fact]
    public void A_song_of_ample_3_gets_the_old_word_only_where_a_tied_bend_can_be()
    {
        AmpleDocument song = Song(3, Tied
            + "\nmidi-clip plain at 1 for 1 {\n  notes \"1:0:1:60:96;bend=200\"\n}\n"
            + "\nmidi-clip made at 1 for 2 {\n  notes c.notes |> transpose(+12)\n}\n");
        SongFacts facts = SongFacts.Of(song.Project, song.Blocks);
        string? Word(int block) => TiedBends.KeepLegacy(song.Blocks[block], facts).Parameters.LastOrDefault(p => p.Name == TiedBends.Parameter)?.Value;
        Assert.Equal((TiedBends.Legacy, null, TiedBends.Legacy), (Word(0), Word(1), Word(2)));
        AmpleDocument quiet = Song(3, "midi-clip a at 1 for 1 {\n  notes 1:0:1:60:96\n}\n\nmidi-clip b at 1 for 1 {\n  notes a.notes |> transpose(+12)\n}\n");
        BlockNode pipeline = quiet.Blocks[1];
        Assert.Same(pipeline, TiedBends.KeepLegacy(pipeline, SongFacts.Of(quiet.Project, quiet.Blocks)));   // nothing in the song bends
    }

    // a helper or a SoundFont alone is no reason: the song gets no word, no note about its version (AMP1150) and no second parse of the check of its migration. A bend can stand in a
    // helper, in one that it calls, and in a component. What an import does is not seen: the old sound is kept (word), and that alone is not told (AMP1150)
    [Theory]
    [InlineData("helper up(Notes n) -> Notes { return n |> transpose(+12) }", "up(a.notes)", false, false)]
    [InlineData("helper up(Notes n) -> Notes { return n |> set(bend=200) }", "up(a.notes)", true, true)]
    [InlineData("helper low(Notes n) -> Notes { return n |> set(bend=200) }\n\nhelper up(Notes n) -> Notes { return low(n) }", "up(a.notes)", true, true)]
    [InlineData("embedded module lift {\n  component koda.notes.lift version 1.0.0 current {\n    id \"test.notes.lift\"\n    input source: Notes\n    output notes: Notes\n    process {\n"
        + "      emit source |> set(bend=200)\n    }\n  }\n}",
        "a.notes |> transpose(+12)", true, true)]
    [InlineData("let Int bendBy = 200", "a.notes |> transpose(+12)", true, true)]   // a constant with the word: in doubt it is used
    [InlineData("let Int up = 12", "a.notes |> transpose(up)", false, false)]
    [InlineData("import \"components/lift.amplec\"", "a.notes |> transpose(+12)", true, false)]
    [InlineData("use groove@1.0 as intro {\n}", "a.notes |> transpose(+12)", true, false)]
    [InlineData("", "a.notes |> transpose(+12)", false, false)]
    [InlineData("", "a.notes |> set(bend=200)", true, true)]
    public void A_pipeline_of_an_older_song_may_bend_only_where_something_it_reads_can(string helper, string notes, bool word, bool told)
    {
        string body = (helper.Length > 0 ? helper + "\n\n" : string.Empty) + "midi-clip a at 1 for 1 {\n  notes 1:0:1:60:96\n}\n\nmidi-clip b at 1 for 1 {\n  notes " + notes
            + "\n}\n\ngm g at 1 for 1 {\n  file pack:musescore-general\n  from b.notes -> notes\n}\n";
        AmpleDocument song = Song(3, body);
        BlockNode pipeline = song.Blocks.Single(b => b.Name == "b");
        Assert.Equal(word, TiedBends.KeepLegacy(pipeline, SongFacts.Of(song)).Parameters.Any(p => p.Name == TiedBends.Parameter));
        Assert.Equal(told, song.Diagnostics.Any(d => d.Code == "AMP1150"));
        // the dialog of a migration says why the word is there: what makes the notes, or that it is not known what an import or a module does
        string why = TiedBends.Meaning(pipeline, SongFacts.Of(song)).Text;
        Assert.StartsWith(!word ? string.Empty : told ? "Its notes are made by a formula" : "The song imports a file or uses a module", why, StringComparison.Ordinal);
        Assert.Equal(word, why.Length > 0);
        Assert.Equal(word, TiedBends.MayBeIn(body.Split('\n')));
    }

    [Theory]
    [InlineData("  loop 2", true)]
    [InlineData("midi-clip a { notes b.notes; loop 2 }", true)]
    [InlineData("# a0 loops back from the last level, loop after loop", false)]
    [InlineData("  notes loops.notes |> transpose(1)", false)]
    public void A_loop_line_is_seen_and_a_word_like_it_is_not(string line, bool seen) => Assert.Equal(seen, LoopCount.MayBeIn([line]));
}
