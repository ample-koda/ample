namespace Ample.Language.Tests;

/// <summary>
/// The basic edits (add, copy, remove a block, a setting, a place, several values at once), each on a song whose blocks stand on one line and on the same song over several
/// lines: both give a song without errors that holds the same blocks, values and cables.
/// </summary>
public sealed class OneLineEditsTests
{
    private const string Song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip a at 1 for 1 { notes 1:0:1:60:100; sustain 64 }\n"
        + "synth good at 1 for 1 { release 200 ms; attack 5 ms; from a.notes -> notes }\nsynth good2 at 1 for 1 { release 100 ms; from a.notes -> notes }\n"
        + "synth lone at 1 for 1 { release 9 ms }\nmixer mix { gains \"-3 -6\"; from good2.audio -> audio2; from good.audio -> audio1 }\nmaster out { from mix.audio -> audio }\n";

    private static string[] Shape(string text)
    {
        AmpleDocument doc = Parser.Parse(text, Corpus.Spec);
        Assert.True(!doc.Diagnostics.Any(d => d.Severity == Severity.Error), string.Join("; ", doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message)) + "\n" + text);
        return [.. doc.Blocks.Select(b => $"{b.Type} {b.Name}: " + string.Join(", ", b.Parameters.Select(p => p.Name + "=" + p.Value))
            + " | " + string.Join(", ", b.Froms.Select(f => $"{f.Block}.{f.Output}->{f.Input}")))];
    }

    private static string Bare(string text) => string.Join('\n', (SpreadText.Of(text, Corpus.Spec)?.Text ?? text).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));

    // the edit on the song on one line and on its twin over several lines
    private static string Both(Func<AmpleDocument, EditResult?> edit, string of = Song)
    {
        string spread = SpreadText.Of(of, Corpus.Spec)!.Text;
        string[] made = new string[2];
        foreach ((string song, int i) in new[] { (of, 0), (spread, 1) })
        {
            AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
            EditResult? result = edit(doc);
            Assert.NotNull(result);
            Assert.True(result.Ok, result.Error);
            made[i] = Edits.Apply(song, result.Edits);
        }

        Assert.Equal(Shape(made[1]), Shape(made[0]));
        Assert.Equal(Bare(made[1]), Bare(made[0]));
        return made[0];
    }

    [Fact]
    public void A_block_is_added() => Assert.Contains(Shape(Both(d => Edits.AddBlock(d, Corpus.Spec, "synth", "fresh"))), s => s.StartsWith("synth fresh:", StringComparison.Ordinal));

    [Fact]
    public void A_block_is_copied() => Assert.Contains("synth twin: release=200 ms, attack=5 ms | a.notes->notes", Shape(Both(d => Edits.CopyBlock(d, "good", "twin"))));

    [Fact]
    public void A_block_that_nothing_reads_is_removed_and_one_that_is_read_is_refused_in_both_forms()
    {
        string[] shape = Shape(Both(d => Edits.RemoveBlock(d, "lone")));
        Assert.DoesNotContain(shape, s => s.StartsWith("synth lone:", StringComparison.Ordinal));
        Assert.Equal(5, shape.Length);
        foreach (string song in new[] { Song, SpreadText.Of(Song, Corpus.Spec)!.Text })
        {
            Assert.Equal("Block \"mix\" still reads from \"good\".", Edits.RemoveBlock(Parser.Parse(song, Corpus.Spec), "good").Error);
        }
    }

    // at once is not for a block on one line (the first value writes it over several lines): the function says so with null, and the one that falls back writes both
    [Fact]
    public void Several_values_are_set_one_after_the_other_on_a_block_on_one_line()
    {
        (string Name, string Value)[] changes = [("release", "300 ms"), ("attack", "9 ms")];
        string spread = SpreadText.Of(Song, Corpus.Spec)!.Text;
        Assert.Null(Edits.SetParametersAtOnce(Parser.Parse(Song, Corpus.Spec), "good", changes, Corpus.Spec));
        (string? one, string? error) = Edits.WithParameters(Parser.Parse(Song, Corpus.Spec), Song, "good", changes, t => Parser.Parse(t, Corpus.Spec), Corpus.Spec);
        Assert.Null(error);
        (string? many, _) = Edits.WithParameters(Parser.Parse(spread, Corpus.Spec), spread, "good", changes, t => Parser.Parse(t, Corpus.Spec), Corpus.Spec);
        Assert.Equal(Shape(many!), Shape(one!));
        Assert.Contains("synth good: release=300 ms, attack=9 ms | a.notes->notes", Shape(one!));
        Assert.Contains("synth good2: release=100 ms | a.notes->notes", Shape(one!));
    }

    [Fact]
    public void Blocks_are_inserted() =>
        Assert.Contains(Shape(Both(d => Edits.InsertBlocks(d, "synth extra at 1 for 1 { release 50 ms }"))), s => s.StartsWith("synth extra:", StringComparison.Ordinal));

    [Fact]
    public void A_place_is_set_for_one_block_and_for_several()
    {
        Both(d => Edits.SetLayout(d, "good", 40, 80));
        Both(d => Edits.SetLayouts(d, [("good", 40, 80), ("mix", 200, 80)]));
    }

    [Fact]
    public void A_setting_of_the_song_is_set_and_removed()
    {
        string set = Both(d => Edits.SetSetting(d, "demo.speed", "2"));
        Assert.Contains("demo.speed", set, StringComparison.Ordinal);
        EditResult removed = Edits.RemoveSetting(Parser.Parse(set, Corpus.Spec), "demo.speed");
        Assert.True(removed.Ok, removed.Error);
        Assert.Equal(Shape(Song), Shape(Edits.Apply(set, removed.Edits)));
    }

    // tempo and meter are written in the composition line and the timeline of the song, never in a block: the blocks on one line stay as they are
    [Fact]
    public void A_tempo_and_a_meter_are_set_from_a_bar_on()
    {
        string tempo = Both(d => TimelineEdits.TempoAt(d, Corpus.Spec, 2, 90));
        foreach (string line in Song.Split('\n').Skip(1)) Assert.Contains(line, tempo, StringComparison.Ordinal);
        string meter = Both(d => TimelineEdits.MeterAt(d, Corpus.Spec, 2, 3, 4));
        foreach (string line in Song.Split('\n').Skip(1)) Assert.Contains(line, meter, StringComparison.Ordinal);
    }

    // a timeline block cannot stand on one line (the parser refuses the line), so the edits that write inside it, by lines, never meet one: when that changes, this is red
    [Fact]
    public void A_timeline_block_on_one_line_is_not_read()
    {
        const string head = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n";
        AmpleDocument one = Parser.Parse(head + "timeline { tempo 140 at 17; meter 3/4 at 5 }\n", Corpus.Spec);
        Assert.Contains(one.Diagnostics, d => d.Code == "AMP1100" && d.Line == 2);
        Assert.Null(one.Project?.Timeline?.Block);
        AmpleDocument several = Parser.Parse(head + "timeline {\n  tempo 140 at 17\n  meter 3/4 at 5\n}\n", Corpus.Spec);
        Assert.DoesNotContain(several.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(2, several.Project!.Timeline!.Entries.Count);
    }

    // a rename runs over the whole song: a helper that is called in two blocks on one line, twice in one of them
    [Fact]
    public void A_helper_is_renamed_in_every_call_of_blocks_on_one_line()
    {
        const string song = "composition \"x\" { ample 4  tempo 100  master-seed 1 }\n\nhelper canonVoice(Notes source, Interval by, Duration delay = 2bars) -> Notes {\n"
            + "  source |> transpose(by) |> shift(delay)\n}\n\nmidi-clip theme at 1 for 4 { notes 1:0:1:60:100 }\n"
            + "midi-clip echo at 1 for 4 { notes theme.notes |> canonVoice(+7); sustain 64 }\n"
            + "midi-clip echo2 at 1 for 4 { notes theme.notes |> canonVoice(+12) |> canonVoice(-12, 1bars) }\n";
        Shape(song);
        string renamed = Both(d => Edits.RenameHelper(d, "canonVoice", "echoVoice"), song);
        Assert.DoesNotContain("canonVoice", renamed, StringComparison.Ordinal);
        Assert.Equal(4, renamed.Split("echoVoice(").Length - 1);   // the declaration and three calls
        Assert.Contains("; sustain 64 }", renamed, StringComparison.Ordinal);
    }

    [Fact]
    public void A_copy_for_the_clipboard_holds_the_same_blocks()
    {
        AmpleDocument one = Parser.Parse(Song, Corpus.Spec), many = Parser.Parse(SpreadText.Of(Song, Corpus.Spec)!.Text, Corpus.Spec);
        Assert.Equal(Bare(BlockCopy.Copied(many, Corpus.Spec, ["good", "mix"])), Bare(BlockCopy.Copied(one, Corpus.Spec, ["good", "mix"])));
        Assert.Equal(Bare(BlockCopy.Copy(many, ["good", "mix"], _ => null)), Bare(BlockCopy.Copy(one, ["good", "mix"], _ => null)));
    }
}
