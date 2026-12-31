using Ample.Language;

namespace Ample.Server.Tests;

/// <summary>A build that leaves a broken block out: a block on one line that reads it loses that cable, not itself.</summary>
public sealed class BrokenBlocksOneLineTests
{
    [Fact]
    public void A_block_on_one_line_that_reads_a_broken_block_stays_in_the_build()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        const string song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip a at 1 for 1 { notes 1:0:1:60:100 }\n"
            + "synth bad at 1 for 1 {\n  no-such-setting 3\n  from a.notes -> notes\n}\nsynth good at 1 for 1 { release 200 ms; from a.notes -> notes }\n"
            + "mixer mix { from bad.audio -> audio1; from good.audio -> audio2 }\nmaster out { from mix.audio -> audio }\n";
        string? cleaned = BrokenBlocks.Skip(song, spec, _ => new ParseOptions(), out IReadOnlyList<SkippedBlock> skipped);
        Assert.NotNull(cleaned);
        Assert.Equal(["bad"], skipped.Select(s => s.Block));
        AmpleDocument doc = Parser.Parse(cleaned, spec);
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Code} {d.Message}"));
        Assert.Equal(["a", "good", "mix", "out"], doc.Blocks.Select(b => b.Name));
        Assert.Equal(["good"], doc.Blocks.Single(b => b.Name == "mix").Froms.Select(f => f.Block));
    }

    // the cable to a block that is left out is found by what the parser read, however it is written; the other cable of the line stays
    [Theory]
    [InlineData("from bad.audio -> audio1", true)]
    [InlineData("from \"bad\".audio -> audio1", true)]
    [InlineData("from\tbad.audio -> audio1", true)]
    [InlineData("from bad.audio->audio1", true)]
    [InlineData("from  bad.audio  ->  audio1", false)]   // two spaces in a cable are not read in a block on one line (AMP1107), so this form is tried over several lines only
    public void A_cable_to_a_block_that_is_left_out_goes_however_it_is_written(string cable, bool alsoOnOneLine)
    {
        foreach (bool oneLine in alsoOnOneLine ? new[] { true, false } : [false])
        {
            string mixer = oneLine ? "mixer mix { " + cable + "; from good.audio -> audio2 }\n" : "mixer mix {\n  " + cable + "\n  from good.audio -> audio2\n}\n";
            string song = Head + "midi-clip a at 1 for 1 { notes 1:0:1:60:100 }\nsynth bad at 1 for 1 {\n  no-such-setting 3\n  from a.notes -> notes\n}\n"
                + "synth good at 1 for 1 { from a.notes -> notes }\n" + mixer + "master out { from mix.audio -> audio }\n";
            (string? cleaned, IReadOnlyList<SkippedBlock> skipped) = Skip(song);
            Assert.Equal(["bad"], skipped.Select(s => s.Block));
            Assert.NotNull(cleaned);
            SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
            Assert.Equal(["good"], Parser.Parse(cleaned, spec).Blocks.Single(b => b.Name == "mix").Froms.Select(f => f.Block));
            Assert.Equal(LineOf(song, "master out"), LineOf(cleaned, "master out"));
        }
    }

    private const string Head = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n";

    private static (string? Text, IReadOnlyList<SkippedBlock> Skipped) Skip(string song)
    {
        SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        string? cleaned = BrokenBlocks.Skip(song, spec, _ => new ParseOptions(), out IReadOnlyList<SkippedBlock> skipped);
        if (cleaned is null) return (cleaned, skipped);
        // the rule: every block of the song is in what is built or in the list of what was left out, and nothing is in both
        HashSet<string> built = [.. Parser.Parse(cleaned, spec).Blocks.Select(b => b.Name)];
        HashSet<string> named = [.. skipped.Select(s => s.Block)];
        foreach (string name in Parser.Parse(song, spec).Blocks.Select(b => b.Name))
        {
            Assert.True(built.Contains(name) != named.Contains(name), $"{name}: built {built.Contains(name)}, named {named.Contains(name)}");
        }

        Assert.Equal(song.Split('\n').Length, cleaned.Split('\n').Length);
        return (cleaned, skipped);
    }

    private const string Broken = "midi-clip a at 1 for 1 { notes 1:0:1:60:100 }\nsynth bad at 1 for 1 {\n  no-such-setting 3\n  from a.notes -> notes\n}\n"
        + "synth good at 1 for 1 { from a.notes -> notes }\n";

    // a line of a block over several lines with a cable that goes and something else: only the cable goes
    [Theory]
    [InlineData("from bad.audio -> audio1; from good.audio -> audio2")]
    [InlineData("from good.audio -> audio2; from bad.audio -> audio1")]
    [InlineData("from bad.audio -> audio1; gains \"-3 -3\"; from good.audio -> audio2   # the two")]
    public void A_cable_that_goes_leaves_the_rest_of_its_line(string line)
    {
        string song = Head + Broken + "mixer mix {\n  " + line + "\n}\nmaster out { from mix.audio -> audio }\n";
        (string? cleaned, IReadOnlyList<SkippedBlock> skipped) = Skip(song);
        Assert.Equal(["bad"], skipped.Select(s => s.Block));
        Assert.NotNull(cleaned);
        SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        BlockNode mix = Parser.Parse(cleaned, spec).Blocks.Single(b => b.Name == "mix");
        Assert.Equal(["good"], mix.Froms.Select(f => f.Block));
        Assert.Equal(line.Contains("gains", StringComparison.Ordinal), mix.Parameters.Any(p => p.Name == "gains"));
        Assert.DoesNotContain("bad", cleaned.Split('\n')[LineOf(song, line) - 1], StringComparison.Ordinal);
        Assert.Equal(LineOf(song, "master out"), LineOf(cleaned, "master out"));
    }

    // a block that reads notes from a synth is an error itself (AMP2028): both are named in the first round, each with its own code and its line in the song as written.
    // The block that becomes an error only after a round is in A_block_that_breaks_in_the_second_round_names_its_line_in_the_song_as_written and in the chain.
    [Fact]
    public void A_block_that_only_read_what_is_left_out_is_named_with_its_line()
    {
        string song = Head + Broken + "midi-clip only at 1 for 1 { notes bad.notes |> transpose(+3) }\n"
            + "synth uses at 1 for 1 { from only.notes -> notes }\nmixer mix { from good.audio -> audio1; from uses.audio -> audio2 }\n"
            + "master out { from mix.audio -> audio }\n";
        (string? cleaned, IReadOnlyList<SkippedBlock> skipped) = Skip(song);
        Assert.NotNull(cleaned);
        Assert.Equal(["bad", "only"], skipped.Select(s => s.Block));
        Assert.Equal(["AMP2003", "AMP2028"], skipped.Select(s => s.Code));
        Assert.Equal([LineOf(song, "no-such-setting"), LineOf(song, "midi-clip only")], skipped.Select(s => s.Line));
    }

    // when a line does not hold the cables that were read from it, the block goes as a whole and is named, with its line; what reads from it loses that cable
    [Theory]
    [InlineData("mixer side { from bad.audio -> audio1 }", "mixer side { gains \"0\" }")]
    [InlineData("mixer side {\n  from bad.audio -> audio1\n}", "mixer side {\n  gains \"0\"\n}")]   // over several lines: the line it names is its first
    public void A_block_whose_cable_cannot_be_told_apart_is_named_and_not_dropped_in_silence(string side, string sideAsRead)
    {
        string song = Head + Broken + side + "\nmixer mix { from good.audio -> audio1; from side.audio -> audio2 }\nmaster out { from mix.audio -> audio }\n";
        SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        AmpleDocument read = Parser.Parse(song, spec);
        List<SkippedBlock> found = [new SkippedBlock("bad", "AMP2003", "broken", LineOf(song, "no-such-setting"))];
        string other = song.Replace(side, sideAsRead, StringComparison.Ordinal);   // the same lines, not the cable that was read
        string cleaned = BrokenBlocks.Remove(other, read, ["bad"], found);
        Assert.Equal(["bad", "side"], found.Select(s => s.Block));
        Assert.Equal(LineOf(song, "mixer side"), found[1].Line);
        Assert.Contains("\"bad\"", found[1].Message, StringComparison.Ordinal);
        Assert.Equal(["good"], Parser.Parse(cleaned, spec).Blocks.Single(b => b.Name == "mix").Froms.Select(f => f.Block));
        Assert.DoesNotContain(Parser.Parse(cleaned, spec).Blocks, b => b.Name == "side");
        Assert.Equal(LineOf(song, "master out"), LineOf(cleaned, "master out"));
    }

    // a chain of blocks that each read the one before: every one that goes is named, and what is left is built
    [Fact]
    public void A_chain_behind_a_broken_block_is_named_block_by_block()
    {
        string chain = string.Concat(Enumerable.Range(1, 14).Select(i => $"midi-clip c{i} at 1 for 1 {{ notes c{i - 1}.notes |> transpose(+1) }}\n"));
        string song = Head + "midi-clip c0 at 1 for 1 { notes 1:0:1:60:100; no-such-setting 3 }\n" + chain + "synth s at 1 for 1 { from c14.notes -> notes }\nmaster out { from s.audio -> audio }\n";
        (string? cleaned, IReadOnlyList<SkippedBlock> skipped) = Skip(song);
        Assert.NotNull(cleaned);
        Assert.Equal(Enumerable.Range(0, 15).Select(i => "c" + i), skipped.Select(s => s.Block));
        foreach (SkippedBlock s in skipped) Assert.Equal(LineOf(song, "midi-clip " + s.Block + " "), s.Line);
    }

    // the 1-based line of the first line that holds a text
    private static int LineOf(string song, string text) => Array.FindIndex(song.Split('\n'), l => l.Contains(text, StringComparison.Ordinal)) + 1;

    // the line that a skipped block names is a line of the song as the person wrote it
    [Theory]
    [InlineData("midi-clip a at 1 for 1 { notes 1:0:1:60:100 }\n")]
    [InlineData("midi-clip a at 1 for 1 { notes 1:0:1:60:100; sustain 64 }\nsynth first at 1 for 1 { release 200 ms; attack 5 ms; from a.notes -> notes }\n")]
    public void A_skipped_block_names_its_line_in_the_song_as_written_with_blocks_on_one_line_before_it(string before)
    {
        string song = Head + before + "synth bad at 1 for 1 {\n  from a.notes -> notes\n  no-such-setting 3\n}\nmaster out { from bad.audio -> audio }\n";
        (_, IReadOnlyList<SkippedBlock> skipped) = Skip(song);
        Assert.Equal("bad", skipped[0].Block);
        Assert.Equal(LineOf(song, "no-such-setting"), skipped[0].Line);
    }

    [Fact]
    public void A_broken_block_that_is_itself_on_one_line_names_that_line()
    {
        string song = Head + "midi-clip a at 1 for 1 { notes 1:0:1:60:100 }\nsynth bad at 1 for 1 { from a.notes -> notes; no-such-setting 3 }\n"
            + "synth good at 1 for 1 { from a.notes -> notes }\nmaster out { from good.audio -> audio }\n";
        (string? cleaned, IReadOnlyList<SkippedBlock> skipped) = Skip(song);
        Assert.Equal(["bad"], skipped.Select(s => s.Block));
        Assert.Equal(LineOf(song, "synth bad"), skipped[0].Line);
        Assert.NotNull(cleaned);
        Assert.Equal(song.Split('\n').Length, cleaned.Split('\n').Length);   // the lines of what is built are the lines of the song
        Assert.Equal(LineOf(song, "master out"), LineOf(cleaned, "master out"));
    }

    // a block with two errors is named once, with its first error: code, message and line are of that one
    [Fact]
    public void A_block_with_two_errors_is_named_once_with_its_first_error()
    {
        string song = Head + "midi-clip a at 1 for 1 { notes 1:0:1:60:100 }\nsynth bad at 1 for 1 {\n  no-such-setting 3\n  from a.notes -> notes\n  nor-this-one 4\n}\n"
            + "synth good at 1 for 1 { from a.notes -> notes }\nmaster out { from good.audio -> audio }\n";
        (string? cleaned, IReadOnlyList<SkippedBlock> skipped) = Skip(song);
        Assert.NotNull(cleaned);
        SkippedBlock bad = Assert.Single(skipped);
        Assert.Equal(("bad", "AMP2003", LineOf(song, "no-such-setting")), (bad.Block, bad.Code, bad.Line));
        Assert.Contains("no-such-setting", bad.Message, StringComparison.Ordinal);
    }

    // round two: a block that is an error only after the first round is found in a text that lost lines above it
    [Fact]
    public void A_block_that_breaks_in_the_second_round_names_its_line_in_the_song_as_written()
    {
        string song = Head + "midi-clip first at 1 for 1 { notes 1:0:1:60:100; sustain 64 }\nmidi-clip bad at 1 for 1 {\n  notes 1:0:1:60:100\n  no-such-setting 3\n}\n"
            + "synth good at 1 for 1 { from first.notes -> notes }\n"
            + "midi-clip late at 1 for 1 {\n  notes bad.notes |> transpose(+3)\n}\n"
            + "master out { from good.audio -> audio }\n";
        (string? cleaned, IReadOnlyList<SkippedBlock> skipped) = Skip(song);
        Assert.Equal(["bad", "late"], skipped.Select(s => s.Block));
        Assert.Equal(LineOf(song, "notes bad.notes"), skipped[1].Line);
        Assert.NotNull(cleaned);
        Assert.Equal(LineOf(song, "master out"), LineOf(cleaned, "master out"));
    }
}
