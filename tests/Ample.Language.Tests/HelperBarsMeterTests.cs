namespace Ample.Language.Tests;

/// <summary>A bar in a helper, a length or a step, is a bar of the song's meter from ample 4 (issue 3360); ample 3 and older keep the 4/4 count.</summary>
public sealed class HelperBarsMeterTests
{
    private static string Song(int version, string meter, string expression) =>
        $"composition \"m\" {{ ample {version}  tempo 120  meter {meter}  master-seed 1 }}\n\n" +
        "helper place(Notes part, Duration at) -> Notes {\n  part |> shift(at)\n}\n\n" +
        "midi-clip src {\n  notes 1:0:1:60:100\n  bars 1\n}\n\n" +
        $"midi-clip c {{\n  notes {expression}\n  bars 8\n}}\n";

    private static string Notes(int version, string meter, string expression) =>
        Parser.Parse(Song(version, meter, expression), Corpus.Spec, new ParseOptions { ApplyNoteFlow = true })
            .Blocks.Single(b => b.Name == "c").Parameters.Single(p => p.Name == "notes").Value;

    [Theory]
    [InlineData("6/8")]
    [InlineData("3/4")]
    [InlineData("7/8")]
    [InlineData("4/4")]
    public void A_helper_and_the_direct_form_give_the_same_bar(string meter)
    {
        string direct = Notes(4, meter, "src.notes |> shift(4bars)");
        Assert.Equal(direct, Notes(4, meter, "place(src.notes, 4bars)"));
        Assert.StartsWith(meter == "4/4" ? "5:0:" : "5:", direct, StringComparison.Ordinal);
    }

    [Fact]
    public void In_6_8_four_bars_are_bar_5_in_a_helper()
    {
        Assert.StartsWith("5:0:1:60:100", Notes(4, "6/8", "place(src.notes, 4bars)"), StringComparison.Ordinal);
    }

    [Fact]
    public void Ample_3_keeps_the_four_beat_bar_in_a_helper()
    {
        Assert.StartsWith("6:1:1:60:100", Notes(3, "6/8", "place(src.notes, 4bars)"), StringComparison.Ordinal);
        Assert.StartsWith("5:0:1:60:100", Notes(3, "6/8", "src.notes |> shift(4bars)"), StringComparison.Ordinal);
    }

    // web/lib/test/helper-bars-meter.test.mjs has the same clips
    [Theory]
    [InlineData("4/4")]
    [InlineData("3/4")]
    [InlineData("7/8")]
    public void A_clip_that_reads_another_pipeline_clip_has_the_meter_of_the_song(string meter)
    {
        const string three = "1:0:1:60:100 2:0:1:62:100 3:0:1:64:100";
        string Read(string step) => Heard(
            $"composition \"m\" {{ ample 4  tempo 120  meter {meter}  master-seed 1 }}\n\nhelper same(Notes n) -> Notes {{\n  n\n}}\n\nmidi-clip src {{\n  notes {three}\n}}\n\n" +
            $"midi-clip mid {{\n  notes src.notes |> transpose(0)\n}}\n\nmidi-clip c {{\n  notes mid.notes |> {step}\n}}\n");
        Assert.Equal("1:0:1:62:100", Read("bars(2..=2)"));
        Assert.Equal(three, Read("transpose(0)"));
        Assert.Equal(three, Read("same()"));
    }

    // web/lib/test/helper-bars-meter.test.mjs has the same clips
    private const string Second = "helper second(Notes n) -> Notes {\n  n |> bars(2..=2)\n}\n\n";
    private const string Source = "midi-clip src {\n  notes 1:0:1:60:100 2:0:1:62:100 3:0:1:64:100\n}\n\n";

    private static string Head(int version, string meter) => $"composition \"m\" {{ ample {version}  tempo 120  meter {meter}  master-seed 1 }}\n\n";

    [Theory]
    [InlineData("4/4", "1:0:1:62:100")]
    [InlineData("3/4", "1:2:1:64:100")]
    [InlineData("7/8", "1:3:0.5:64:100;tie=1000000 2:0:0.5:64:100;tie=1000000")]
    public void A_step_in_a_helper_counts_the_bars_of_the_song_from_ample_4(string meter, string old)
    {
        string three = Head(3, meter) + Second + Source + "midi-clip c {\n  notes second(src.notes)\n}\n", migrated = AmpleMigration.Plan(three, Corpus.Spec).Text;
        Assert.Equal(old, Heard(three));
        Assert.Equal("1:0:1:62:100", Heard(three.Replace("ample 3", "ample 4", StringComparison.Ordinal)));
        Assert.Equal(old, Heard(migrated));
        Assert.Equal(meter != "4/4", migrated.Contains("helper-bars " + HelperBars.Legacy, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("3/4")]
    [InlineData("7/8")]
    public void The_order_of_the_clips_does_not_change_the_bars(string meter)
    {
        const string reader = "midi-clip c {\n  notes second(mid.notes)\n}\n\n", mid = "midi-clip mid {\n  notes second(src.notes) |> repeat(2)\n}\n\n";
        string head = Head(4, meter) + Second + Source;
        Assert.Equal("1:0:1:62:100", Heard(head + mid + reader));
        Assert.Equal("1:0:1:62:100", Heard(head + reader + mid));
    }

    [Theory]
    [InlineData(3, "3/4")]
    [InlineData(4, "3/4")]
    [InlineData(4, "7/8")]
    public void A_bake_of_notes_that_a_helper_works_out_plays_what_was_heard_before_it(int version, string meter)
    {
        string song = Head(version, meter) + "helper same(Notes n) -> Notes {\n  n\n}\n\n" + Source + "midi-clip c {\n  notes same(src.notes)\n    |> bake take\n}\n";
        Assert.Equal(Heard(song), Heard(NoteBake.Bake(song, Corpus.Spec, "c", "take", null, new ParseOptions()).Text));
        string kept = song.Replace("    |> bake take\n", "    |> bake take\n  helper-bars " + HelperBars.Legacy + "\n", StringComparison.Ordinal);
        if (meter == "3/4") Assert.Equal(Heard(kept), Heard(NoteBake.Bake(kept, Corpus.Spec, "c", "take", null, new ParseOptions()).Text));
    }

    // an expression that names no bars has a span in whole bars, and another clip counts with it
    [Fact]
    public void A_clip_that_reads_the_span_of_a_helper_keeps_its_notes_through_the_migration()
    {
        string three = Head(3, "3/4") + "midi-clip mid {\n  notes Note()\n}\n\nmidi-clip c {\n  notes mid.notes |> repeat(2)\n}\n";
        Assert.Equal(Heard(three), Heard(AmpleMigration.Plan(three, Corpus.Spec).Text));
        Assert.NotEqual(Heard(three), Heard(three.Replace("ample 3", "ample 4", StringComparison.Ordinal)));
        Assert.Contains(AmpleVersions.StepsFor(three.Split('\n')), s => s.Key == "AmpleVersions.HelperBarsMeterFrom");
    }

    // every way a length in bars gets through the language: straight, nested, a default, a constant, a sum, a condition, a returned duration
    private const string Ways = """
        let len = 4bars
        helper place(Notes part, Duration at) -> Notes {
          part |> shift(at)
        }
        helper outer(Notes part) -> Notes {
          place(part, 4bars)
        }
        helper far(Notes part, Duration at = 4bars) -> Notes {
          part |> shift(at)
        }
        helper long() -> Duration {
          4bars
        }

        """;

    private static readonly string[] Expressions =
    [
        "place(src.notes, 4bars)", "outer(src.notes)", "far(src.notes)", "src.notes |> shift(len)", "src.notes |> shift(long())", "src.notes |> shift(2 * 2bars)",
        "src.notes |> outer()",
    ];

    public static TheoryData<string, string> Cases()
    {
        TheoryData<string, string> cases = [];
        foreach (string expression in Expressions)
            foreach (string meter in new[] { "3/4", "6/8", "7/8" }) cases.Add(meter, expression);
        return cases;
    }

    private static string Whole(int version, string meter, string expression) =>
        $"composition \"m\" {{ ample {version}  tempo 120  meter {meter}  master-seed 1 }}\n\n{Ways}" +
        $"midi-clip src {{\n  notes 1:0:1:60:100\n  bars 1\n}}\n\nmidi-clip c {{\n  notes {expression}\n  bars 8\n}}\n";

    private static string Heard(string song)
    {
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc.Blocks.Single(b => b.Name == "c").Parameters.Single(p => p.Name == "notes").Value;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_migration_keeps_every_note_and_writes_the_word_only_where_it_is_heard(string meter, string expression)
    {
        string old = Whole(3, meter, expression), migrated = AmpleMigration.Plan(old, Corpus.Spec).Text;
        Assert.Contains("ample 4", migrated, StringComparison.Ordinal);
        Assert.Equal(2, migrated.Split("helper-bars " + HelperBars.Legacy).Length);   // in the clip that counts, not in the other
        Assert.Equal(Heard(old), Heard(migrated));
        Assert.NotEqual(Heard(old), Heard(old.Replace("ample 3", "ample 4", StringComparison.Ordinal)));   // without the word the notes move
        Assert.Equal(migrated, AmpleMigration.Plan(migrated, Corpus.Spec).Text);
    }

    [Theory]
    [InlineData("4/4", "place(src.notes, 4bars)")]
    [InlineData("3/4", "src.notes |> shift(4bars)")]       // a step counted the song's meter always
    public void A_clip_that_both_versions_play_the_same_gets_no_word(string meter, string expression)
    {
        string old = Whole(3, meter, expression), migrated = AmpleMigration.Plan(old, Corpus.Spec).Text;
        Assert.DoesNotContain(HelperBars.Parameter, migrated, StringComparison.Ordinal);
        Assert.Equal(Heard(old), Heard(migrated));
        Assert.Equal(Heard(old), Heard(old.Replace("ample 3", "ample 4", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_word_of_a_clip_goes_before_its_version()
    {
        string three = Whole(3, "3/4", "outer(src.notes)"), four = Whole(4, "3/4", "outer(src.notes)");
        static string With(string song, string word) => song.Replace("  bars 8\n", $"  bars 8\n  helper-bars {word}\n", StringComparison.Ordinal);
        Assert.Equal(Heard(four), Heard(With(three, HelperBars.Meter)));
        Assert.Equal(Heard(three), Heard(With(four, HelperBars.Legacy)));
        Assert.Contains(With(four, HelperBars.Legacy), AmpleMigration.Plan(With(four, HelperBars.Legacy), Corpus.Spec).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_bake_stage_of_an_older_song_keeps_its_notes_through_the_migration()
    {
        string old = Whole(3, "3/4", "outer(src.notes)\n    |> bake take");
        BakeOutcome baked = NoteBake.Bake(old, Corpus.Spec, "c", "take", null, new ParseOptions());
        string migrated = AmpleMigration.Plan(baked.Text, Corpus.Spec).Text;
        Assert.Equal(Heard(baked.Text), Heard(migrated));
    }

    // a baked value is the one the build works out: in the bars of the clip, 4 beats in ample 3 and with the word
    [Theory]
    [InlineData(3, "")]
    [InlineData(4, "")]
    [InlineData(4, "  helper-bars ample-legacy-v0.3.2\n")]
    public void A_clock_value_in_bars_is_baked_as_the_clip_plays_it(int version, string word)
    {
        const string call = "src.notes |> shift(late(2bars))";
        string song = Head(version, "3/4") + "dynamic helper late(Duration by) -> Duration {\n  return by * (currentTime().second + 1)\n}\n\n" + Source
            + $"midi-clip c {{\n  notes {call}\n{word}}}\n";
        DateTime at = new(2026, 10, 26, 12, 0, 0);
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec, new ParseOptions { ApplyNoteFlow = true, Clock = () => at });
        string heard = doc.Blocks.Single(b => b.Name == "c").Parameters.Single(p => p.Name == "notes").Value;
        AmpleDocument written = Parser.Parse(song, Corpus.Spec);
        int line = written.Lines.ToList().FindIndex(l => l.Contains(call, StringComparison.Ordinal)) + 1, col = written.Lines[line - 1].IndexOf("late", StringComparison.Ordinal) + 1;
        foreach (EditResult edit in new[] { Edits.BakeDynamicHelpers(written, at), Edits.BakeCallSite(written, line, col, at) })
        {
            Assert.Null(edit.Error);
            Assert.Equal(heard, Heard(Edits.Apply(song, edit.Edits)));
        }
    }

    // an assert runs in an evaluation of its own: it reads a bar as the helper around it does
    [Fact]
    public void An_assertion_of_an_older_song_counts_the_bars_of_its_song()
    {
        string song = Whole(3, "3/4", "check(src.notes)")
            .Replace("midi-clip src", "settings { diagnostics.assertions on }\n\nmidi-clip src", StringComparison.Ordinal)
            .Replace("let len = 4bars\n", "helper check(Notes part) -> Notes {\n  assert 1bar == 4beats\n  part\n}\n", StringComparison.Ordinal);
        static IEnumerable<string> Failed(string text) => Parser.Parse(text, Corpus.Spec, new ParseOptions { ApplyNoteFlow = true }).Diagnostics.Select(d => d.Code + " " + d.Message);
        Assert.DoesNotContain(Failed(song), d => d.StartsWith("AMP6004", StringComparison.Ordinal));
        Heard(song);
        Assert.Contains(Failed(song.Replace("ample 3", "ample 4", StringComparison.Ordinal)), d => d.StartsWith("AMP6004", StringComparison.Ordinal));   // three beats there: the assert does run
    }
}
