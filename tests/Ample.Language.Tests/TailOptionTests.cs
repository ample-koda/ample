namespace Ample.Language.Tests;

/// <summary>
/// The block option <c>tail</c> (a block runs on past its last note on purpose) and AMP2049: the hint counts the tail, its autofix writes the exact
/// difference as a tail, <c>for auto</c> stays a suggestion that is not an autofix, and a span is derived through pipelines over other clips.
/// </summary>
public sealed class TailOptionTests
{
    private const string Head = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\n";

    private static string Song(string clip, string synthFor, string synthBody = "") =>
        Head + clip + "\n\nsynth s at 1 for " + synthFor + " {\n" + synthBody + "  wave sine\n  from c.notes -> notes\n}\n\nmaster out {\n  from s.audio -> audio\n}\n";

    private const string TwoBars = "midi-clip c {\n  notes 1:0:4:60:100 2:0:4:62:100\n}";

    private static IReadOnlyList<Diagnostic> Check(string song) => Parser.Parse(song, Corpus.Spec).Diagnostics;

    private static Diagnostic Hint(string song) => Assert.Single(Check(song), d => d.Code == "AMP2049");

    // the edit of a fix on ASCII text: columns are 1-based, the end column is exclusive
    private static string Apply(string text, Fix fix)
    {
        string[] lines = text.Split('\n');
        int start = lines.Take(fix.Line - 1).Sum(l => l.Length + 1) + fix.Col - 1;
        int end = lines.Take(fix.Line - 1).Sum(l => l.Length + 1) + fix.EndCol - 1;
        return text[..start] + fix.Text + text[end..];
    }

    [Fact]
    public void The_notes_and_the_tail_together_as_long_as_the_part_give_no_hint()
    {
        Assert.DoesNotContain(Check(Song(TwoBars, "3", "  tail 1bar\n")), d => d.Code == "AMP2049");
        Assert.DoesNotContain(Check(Song(TwoBars, "3", "  tail 4beats\n")), d => d.Code == "AMP2049");
        Assert.DoesNotContain(Check(Song(TwoBars, "3", "  tail 2000ms\n")), d => d.Code == "AMP2049");   // 2 s at 120 bpm is 4 beats
    }

    [Fact]
    public void Without_a_tail_the_hint_and_its_message_are_as_before()
    {
        Diagnostic d = Hint(Song(TwoBars, "3"));
        Assert.Equal("The notes that feed this block are 2 bar(s) long, this part says 3.", d.Message);
        Assert.Equal(Severity.Info, d.Severity);
    }

    [Fact]
    public void The_autofix_adds_the_exact_difference_as_a_tail_and_for_auto_is_a_suggestion_next_to_it()
    {
        string song = Song(TwoBars, "3");
        Diagnostic d = Hint(song);
        Assert.NotNull(d.Fix);
        Assert.Equal("Add tail 1bar", d.Fix!.Label);
        Assert.False(d.Fix.Risky);
        Fix auto = Assert.Single(d.Alternatives!);
        Assert.Equal("Use auto span", auto.Label);
        Assert.True(auto.Risky);   // not an autofix: no "fix all", not preferred

        string fixedSong = Apply(song, d.Fix);
        Assert.Contains("synth s at 1 for 3 {\n  tail 1bar\n  wave sine\n", fixedSong, StringComparison.Ordinal);
        Assert.DoesNotContain(Check(fixedSong), x => x.Code == "AMP2049");

        string autoSong = Apply(song, auto);   // the second fix applies the second edit
        Assert.Contains("synth s at 1 for auto {", autoSong, StringComparison.Ordinal);
    }

    [Fact]
    public void A_clip_of_plain_notes_counts_whole_bars_so_the_tail_is_whole_bars_too()
    {
        string clip = "midi-clip c {\n  notes 1:0:4:60:100 2:0:2:62:100\n}";   // the last note ends half way through bar 2: the clip is 2 bars
        Diagnostic d = Hint(Song(clip, "3"));
        Assert.Equal("Add tail 1bar", d.Fix!.Label);
    }

    [Fact]
    public void A_wrong_tail_is_corrected_in_place_and_the_message_names_it()
    {
        string song = Song(TwoBars, "4", "  tail 1bar\n");
        Diagnostic d = Hint(song);
        Assert.Equal("The notes that feed this block are 2 bar(s) long and its tail is 1bar, together 3 bar(s); this part says 4.", d.Message);
        Assert.Equal("Set tail to 2bars", d.Fix!.Label);
        string fixedSong = Apply(song, d.Fix);
        Assert.Contains("  tail 2bars\n", fixedSong, StringComparison.Ordinal);
        Assert.DoesNotContain(Check(fixedSong), x => x.Code == "AMP2049");
    }

    [Fact]
    public void Notes_longer_than_the_part_get_only_the_suggestion()
    {
        Diagnostic d = Hint(Song(TwoBars, "1"));
        Assert.Equal("Use auto span", d.Fix!.Label);
        Assert.True(d.Fix.Risky);
        Assert.True(d.Alternatives is null || d.Alternatives.Count == 0);
    }

    [Fact]
    public void A_tail_longer_than_the_part_gives_the_hint_with_the_right_tail()
    {
        Diagnostic d = Hint(Song(TwoBars, "3", "  tail 8bars\n"));
        Assert.Equal("Set tail to 1bar", d.Fix!.Label);
    }

    [Fact]
    public void For_auto_takes_the_notes_and_the_tail_rounded_up_to_whole_bars()
    {
        AmpleDocument plain = Parser.Parse(Song(TwoBars, "auto"), Corpus.Spec);
        Assert.Equal(2, plain.Blocks.Single(b => b.Name == "s").Parts[0].Length);
        AmpleDocument bar = Parser.Parse(Song(TwoBars, "auto", "  tail 1bar\n"), Corpus.Spec);
        Assert.Equal(3, bar.Blocks.Single(b => b.Name == "s").Parts[0].Length);
        AmpleDocument beat = Parser.Parse(Song(TwoBars, "auto", "  tail 500ms\n"), Corpus.Spec);   // one beat at 120 bpm: 2 bars and a beat is 3 whole bars
        Assert.Equal(3, beat.Blocks.Single(b => b.Name == "s").Parts[0].Length);
    }

    [Fact]
    public void A_clip_for_auto_counts_its_own_tail()
    {
        string song = Head + "midi-clip c at 1 for auto {\n  tail 2bars\n  notes 1:0:4:60:100 2:0:4:62:100\n}\n";
        Assert.Equal(4, Parser.Parse(song, Corpus.Spec).Blocks.Single(b => b.Name == "c").Parts[0].Length);
    }

    [Fact]
    public void A_tail_that_is_not_a_length_is_an_error()
    {
        Diagnostic d = Assert.Single(Check(Song(TwoBars, "3", "  tail 3st\n")), x => x.Code == "AMP2268");
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains(Check(Song(TwoBars, "3", "  tail -1bar\n")), x => x.Code == "AMP2268");
        Assert.Contains(Check(Song(TwoBars, "3", "  tail 2\n")), x => x.Code == "AMP2268");
        Assert.DoesNotContain(Check(Song(TwoBars, "3", "  tail 1.5beats\n")), x => x.Code is "AMP2268" or "AMP2003");
    }

    [Fact]
    public void The_tail_of_the_master_keeps_its_own_meaning()
    {
        string song = Head + "synth s at 1 for 2 {\n  wave sine\n}\n\nmaster out {\n  tail off\n  from s.audio -> audio\n}\n";
        Assert.DoesNotContain(Check(song), x => x.Code is "AMP2268" or "AMP2003");
    }

    [Fact]
    public void A_span_is_derived_through_a_pipeline_over_other_clips()
    {
        // the helper form of Glass Orbit had no hint although the notes are the same: the span of repeat, merge, shift, transpose and concat over plain clips follows
        string clips = "midi-clip held {\n  notes 1:0:4:57:80\n}\n\nmidi-clip c {\n  notes held.notes |> repeat(8) |> merge(held.notes |> transpose(+12) |> repeat(7) |> shift(4bars))"
            + " |> concat(held.notes)\n}";
        Diagnostic d = Hint(Song(clips, "13"));
        Assert.Equal("The notes that feed this block are 12 bar(s) long, this part says 13.", d.Message);
        Assert.Equal("Add tail 1bar", d.Fix!.Label);
        Assert.DoesNotContain(Check(Song(clips, "13", "  tail 1bar\n")), x => x.Code == "AMP2049");
    }

    [Fact]
    public void A_span_that_reads_a_midi_file_is_not_derived_and_gives_no_hint()
    {
        string clips = "midi theme {\n  file \"theme.mid\"\n}\n\nmidi-clip c {\n  notes theme.notes |> repeat(2)\n}";
        Assert.DoesNotContain(Check(Song(clips, "12")), x => x.Code == "AMP2049");
    }

    [Fact]
    public void Span_classes_follow_references_only_when_the_caller_vouches_for_them()
    {
        Assert.Equal("unresolved", NotePipeline.SpanClass("theme.notes |> shift(1beat)"));
        Assert.Equal("derived", NotePipeline.SpanClass("theme.notes |> shift(1beat) |> merge(b.notes)", _ => true));
        Assert.Equal("unresolved", NotePipeline.SpanClass("theme.notes |> merge(b.notes)", name => name == "theme"));
    }

    [Fact]
    public void Tail_lengths_read_and_write_exactly()
    {
        Assert.Equal(4 * NotePipeline.Beat, NotePipeline.TailTicks("1bar", "120"));
        Assert.Equal(NotePipeline.Beat, NotePipeline.TailTicks("500ms", "120"));
        Assert.Equal(NotePipeline.Beat / 2, NotePipeline.TailTicks("0.5beats", "90"));
        Assert.Null(NotePipeline.TailTicks("1 st", "120"));
        Assert.Equal("1bar", NotePipeline.TailText(4 * NotePipeline.Beat));
        Assert.Equal("2bars", NotePipeline.TailText(8 * NotePipeline.Beat));
        Assert.Equal("1beat", NotePipeline.TailText(NotePipeline.Beat));
        Assert.Equal("1.5beats", NotePipeline.TailText(3 * NotePipeline.Beat / 2));
    }
}
