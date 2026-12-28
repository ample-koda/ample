namespace Ample.Language.Tests;

/// <summary>
/// random(...) and walk(...) as the volume or expression of a midi-clip, and calls that are no curve (issue 3136): ample 3 played them at 0 dB for most instruments, ample 4
/// follows the first for every instrument and refuses the second. The migration asks per clip and never stops a song that built.
/// </summary>
public sealed class ClipLevelCurvesTests
{
    private const string Gm = "gm keys at 1 for 1 {\n  from tune.notes -> notes\n}\n\n";
    private const string Piano = "piano grand at 1 for 1 {\n  from tune.notes -> notes\n}\n\n";
    private const string Synth = "synth lead at 1 for 1 {\n  osc 1 { wave saw }\n  from tune.notes -> notes\n}\n\n";
    private const string Random = "random(0.25, -12, -6, seed=3)";
    private const string Key = "ClipLevels.DrawnFrom";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string Song(string lines, string players, int version = 3) =>
        $"composition \"x\" {{ ample {version}  tempo 100  master-seed 1 }}\n\nmidi-clip tune at 1 for 1 {{\n  notes \"1:0:4:60:100\"\n{lines}}}\n\n{players}";

    private static string? Param(string text, string name) =>
        Parse(text).Blocks.Single(b => b.Name == "tune").Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim();

    private static SongMigrationPlan Plan(string text, bool asWritten = false) => AmpleMigration.Plan(text, Corpus.Spec, newSound: asWritten ? _ => true : null);

    [Theory]
    [InlineData("random(0.25, -12, -6, seed=3)", LevelCall.Drawn)]
    [InlineData("walk(0.5s, -12, 0, 3, seed=3)", LevelCall.Drawn)]
    [InlineData("random(0.25, -12, -6, seed=3)  # soft", LevelCall.Drawn)]
    [InlineData("random(1/4, -12, -6, seed=3)", LevelCall.Malformed)]
    [InlineData("random(0.25, -12.5, -6, seed=3)", LevelCall.Malformed)]
    [InlineData("random(0.25, -6, -12, seed=3)", LevelCall.Malformed)]
    [InlineData("random(0.25, -12, -6)", LevelCall.Malformed)]
    [InlineData("walk(0.5, -12, 0, seed=3)", LevelCall.Malformed)]
    [InlineData("wobble(2)", LevelCall.Unknown)]
    [InlineData("auto(1:0, 2:-6)", LevelCall.Curve)]
    [InlineData("lfo(2, -6, 0)", LevelCall.Curve)]
    [InlineData("fadein(1 bars, 1 bars)", LevelCall.Curve)]
    [InlineData("-6", LevelCall.None)]
    [InlineData("loud", LevelCall.None)]
    public void A_call_is_what_the_build_makes_of_it(string value, LevelCall expected) => Assert.Equal(expected, ClipLevels.CallOf(value));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Without_an_answer_the_migration_writes_the_0_that_sounded(int version)
    {
        SongMigrationPlan plan = Plan(Song($"  volume {Random}  # moves\n  expression -6\n", Piano, version));
        Assert.Contains("  volume 0  # moves\n  expression -6\n", plan.Text, StringComparison.Ordinal);
        Assert.False(Assert.Single(plan.Choices, c => c.Step.Key == Key).NewSound);
    }

    [Fact]
    public void As_written_keeps_the_curve_and_the_question_has_the_range_in_dB()
    {
        SongMigrationPlan plan = Plan(Song($"  volume {Random}\n  expression walk(1, -4, 0, 2, seed=1)\n", Piano), asWritten: true);
        Assert.Contains($"  volume {Random}\n", plan.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(ClipLevels.DrawnParameter, plan.Text, StringComparison.Ordinal);
        // -12 with -4 is -16, -6 with 0 is -6
        Assert.Equal(
            $"\"grand\" (piano) did not follow volume {Random} (line 5) and expression walk(1, -4, 0, 2, seed=1) (line 6): 0 dB in ample 3, between -16 and -6 dB as written.",
            Assert.Single(plan.Choices, c => c.Step.Key == Key).Question);
    }

    [Fact]
    public void A_clip_that_a_gm_follows_and_a_piano_does_not_keeps_both_sounds_with_the_word()
    {
        SongMigrationPlan plan = Plan(Song($"  volume {Random}\n", Gm + Piano));
        Assert.Equal(Random, Param(plan.Text, "volume"));
        Assert.Equal(ClipLevels.DrawnLegacy, Param(plan.Text, ClipLevels.DrawnParameter));
        Assert.DoesNotContain(Parse(plan.Text).Diagnostics, d => d.Severity == Severity.Error);
        // only a gm: it followed the curve already, so there is nothing to ask
        Assert.DoesNotContain(Plan(Song($"  volume {Random}\n", Gm)).Choices, c => c.Step.Key == Key);
    }

    [Theory]
    [InlineData("wobble(2)", Gm)]
    [InlineData("wobble(2)", Piano)]
    [InlineData("random(1/4, -12, -6, seed=3)", Piano)]
    [InlineData("random(0.001, -12, -6, seed=3)", Piano)]    // 256,000 values: more than a curve may have
    public void What_ample_4_refuses_is_written_as_0_with_both_answers(string value, string players)
    {
        foreach (bool asWritten in new[] { false, true })
        {
            SongMigrationPlan plan = Plan(Song($"  volume {value}\n", players), asWritten);
            Assert.Equal("0", Param(plan.Text, "volume"));
            Assert.DoesNotContain(Parse(plan.Text).Diagnostics, d => d.Severity == Severity.Error);
            Assert.Contains("is no curve and played at 0 dB: both answers write 0.", Assert.Single(plan.Choices, c => c.Step.Key == Key).Question, StringComparison.Ordinal);
        }
    }

    // #3229: the values run to bar 257 on the clock of the song, from the bar the clip starts in, not at the length of the first bar. 0.1 s is 15,360 values at 40 bpm and 3,072 at 200
    [Theory]
    [InlineData("tempo 200  tempo 40 at 2", 1, "random(0.1s, -12, -6, seed=3)", false)]
    [InlineData("tempo 40  tempo 200 at 2", 1, "random(0.1s, -12, -6, seed=3)", true)]
    [InlineData("tempo 40  tempo 200 at 257", 1, "random(0.1s, -12, -6, seed=3)", false)]
    [InlineData("tempo 40  tempo 200 at 257", 257, "random(0.1s, -12, -6, seed=3)", true)]
    [InlineData("tempo 200  tempo 40 at 2", 1, "walk(0.1, -12, -6, 2, seed=3)", false)]    // the first tenth of a bar is short, the song is long: more than 8192 of them
    [InlineData("tempo 40", 1, "random(0.1s, -12, -6, seed=3)", false)]
    [InlineData("tempo 200", 1, "random(0.1s, -12, -6, seed=3)", true)]
    public void How_many_values_a_random_curve_has_is_counted_on_the_clock_of_the_song(string tempo, int bar, string curve, bool plays)
    {
        string song = Song($"  volume {curve}\n", Piano).Replace("tempo 100", tempo, StringComparison.Ordinal).Replace("tune at 1", $"tune at {bar}", StringComparison.Ordinal);
        Assert.Equal(plays ? curve : "0", Param(Plan(song, asWritten: true).Text, "volume"));
    }

    [Theory]
    [InlineData(Gm)]
    [InlineData(Synth)]    // its sections read the controllers, so it refused the text too
    public void A_malformed_random_that_stopped_the_build_keeps_its_text_and_its_message(string players)
    {
        const string old = "random(1/4, -12, -6, seed=3)";
        BlockNode clip = Parse(Song($"  volume {old}\n", players)).Blocks.Single(b => b.Name == "tune");
        AmpleDocument doc = Parse(Song($"  volume {old}\n", players));
        SongFacts facts = SongFacts.Of(doc.Project, doc.Blocks) with { WritesText = true };
        Assert.Same(clip, ClipLevels.KeepDrawnLegacy(clip, facts));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Migrating_twice_changes_nothing(bool asWritten)
    {
        foreach (string players in new[] { Gm, Piano, Synth, Gm + Piano })
        {
            string once = Plan(Song($"  volume {Random}\n  expression wobble(2)\n", players), asWritten).Text;
            Assert.Equal(once, Plan(once, asWritten).Text);
        }
    }

    [Theory]
    [InlineData("wobble(2)", "The curves are auto, lfo, env, random and walk")]
    [InlineData("random(1/4, -12, -6, seed=3)", "Write volume random(0.5, -12, 0, seed=7)")]
    public void Ample_4_refuses_a_call_that_is_no_curve_and_an_older_song_only_notes_it(string value, string says)
    {
        Diagnostic error = Assert.Single(Parse(Song($"  volume {value}\n", Piano, 4)).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal("AMP5506", error.Code);
        Assert.Equal(5, error.Line);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
        AmpleDocument old = Parse(Song($"  volume {value}\n", Piano));
        Assert.DoesNotContain(old.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Single(old.Diagnostics, d => d.Code == "AMP1157");
    }

    [Fact]
    public void A_build_of_an_older_song_keeps_the_text_and_the_identity()
    {
        BlockNode built = AmpleVersions.ForBuild(Parse(Song($"  volume {Random}\n", Piano))).Blocks.Single(b => b.Name == "tune");
        Assert.True(ClipLevels.IsDrawnLegacy(built, 3));
        Assert.Equal(["notes", "volume"], ClipLevels.Identity(built, built.Parameters).Select(p => p.Name));
        BlockNode four = Parse(Song($"  volume {Random}\n", Piano, 4)).Blocks.Single(b => b.Name == "tune");
        Assert.Equal(["notes", "volume", ClipLevels.DrawnParameter], ClipLevels.Identity(four, four.Parameters).Select(p => p.Name));
        // the word takes the new reading in an older song
        Assert.False(ClipLevels.IsDrawnLegacy(Parse(Song($"  volume {Random}\n  level-curves exact\n", Piano)).Blocks.Single(b => b.Name == "tune"), 3));
    }

    [Theory]
    [InlineData("  volume random(0.25, -12, -6, seed=3)", true)]
    [InlineData("  expression \"wobble(2)\"", true)]
    [InlineData("  volume auto(1:-6, 2:0)", false)]
    [InlineData("  volume -6", false)]
    public void The_look_at_the_text_finds_every_case(string line, bool expected) => Assert.Equal(expected, ClipLevels.MayHaveDrawn([line]));
}
