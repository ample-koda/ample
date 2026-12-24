namespace Ample.Language.Tests;

/// <summary>
/// random(...), walk(...) and calls that are no curve in the pan and the other controllers of a clip: the same step from ample 3 as the volume and expression
/// (<see cref="ClipLevelCurvesTests"/>), so a clip has one question.
/// </summary>
public sealed class ClipControllerCurvesTests
{
    private const string Gm = "gm keys at 1 for 1 {\n  from tune.notes -> notes\n}\n\n";
    private const string Piano = "piano grand at 1 for 1 {\n  from tune.notes -> notes\n}\n\n";
    private const string Tracker = "tracker mod at 1 for 1 {\n  from tune.notes -> notes\n}\n\n";
    private const string Pan = "random(0.25, -50, 70, seed=3)";
    private const string Key = "ClipLevels.DrawnFrom";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string Song(string lines, string players, int version = 3) =>
        $"composition \"x\" {{ ample {version}  tempo 100  master-seed 1 }}\n\nmidi-clip tune at 1 for 1 {{\n  notes \"1:0:4:60:100\"\n{lines}}}\n\n{players}";

    private static SongMigrationPlan Plan(string text, bool asWritten = false) => AmpleMigration.Plan(text, Corpus.Spec, newSound: asWritten ? _ => true : null);

    private static void Builds(string text) => Assert.DoesNotContain(Parse(text).Diagnostics, d => d.Severity == Severity.Error);

    [Fact]
    public void A_random_pan_is_one_question_with_the_level_and_keeps_the_centre_by_default()
    {
        string old = Song($"  volume random(0.25, -12, -6, seed=3)\n  pan {Pan}  # wide\n", Piano);
        SongMigrationPlan kept = Plan(old), written = Plan(old, asWritten: true);
        Assert.Contains("  volume 0\n  pan 0  # wide\n", kept.Text, StringComparison.Ordinal);
        Assert.Contains($"  pan {Pan}  # wide\n", written.Text, StringComparison.Ordinal);
        SoundChoice choice = Assert.Single(kept.Choices, c => c.Block == "tune");
        Assert.Equal(Key, choice.Step.Key);
        Assert.Equal(
            "\"grand\" (piano) did not follow volume random(0.25, -12, -6, seed=3) (line 5): 0 dB in ample 3, between -12 and -6 dB as written. "
            + $"\"grand\" (piano) did not follow pan {Pan} (line 6): the centre in ample 3, between -50 and 70 as written.",
            choice.Question);
        Builds(kept.Text);
        Builds(written.Text);
    }

    [Fact]
    public void A_random_pan_that_a_gm_follows_and_a_piano_does_not_keeps_both_with_the_word()
    {
        string text = Plan(Song($"  pan {Pan}\n", Gm + Piano)).Text;
        Assert.Contains($"  pan {Pan}\n", text, StringComparison.Ordinal);
        Assert.Contains("level-curves ample-legacy-v0.3.1", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Plan(Song($"  pan {Pan}\n", Gm)).Choices, c => c.Step.Key == Key);
    }

    [Theory]
    [InlineData("modwheel random(0.25, 0, 100, seed=3)")]
    [InlineData("sustain walk(0.25, 0, 100, 30, seed=3)")]
    [InlineData("cc \"74=random(0.25, 0, 127, seed=3)\"")]
    public void A_random_controller_was_followed_by_who_reads_it_so_nothing_is_asked(string line)
    {
        foreach (string players in new[] { Gm, Piano, Gm + Piano }) Assert.DoesNotContain(Plan(Song($"  {line}\n", players)).Choices, c => c.Step.Key == Key);
        Builds(Song($"  {line}\n", Gm, 4));
    }

    [Theory]
    [InlineData("pan wobble(2)", Piano, "pan 0")]
    [InlineData("pan wobble(2)", Gm, "pan \"\"")]    // a pan in the centre would make the gm stereo
    [InlineData("modwheel wobble(2)", Gm, "modwheel \"\"")]
    [InlineData("sustain wobble(2)", Piano, "sustain \"\"")]
    [InlineData("reverb_send random(1/4, 0, 100, seed=1)", Piano, "reverb_send \"\"")]
    [InlineData("chorus_send wobble(2)", Gm, "chorus_send \"\"")]
    [InlineData("cc \"74=wobble(2) 1=40\"", Gm, "cc \"1=40\"")]
    [InlineData("cc \"74=wobble(2)\"", Gm, "cc \"\"")]
    [InlineData("cc 74=wobble(2)", Gm, "cc \"\"")]
    [InlineData("pan \"wobble(2)\"", Gm, "pan \"\"")]
    public void A_call_that_is_no_curve_is_taken_out_with_both_answers_and_the_song_keeps_building(string line, string players, string expected)
    {
        foreach (bool asWritten in new[] { false, true })
        {
            SongMigrationPlan plan = Plan(Song($"  {line}\n", players), asWritten);
            Assert.Contains($"  {expected}\n", plan.Text, StringComparison.Ordinal);
            Assert.Contains("(line 5) is no curve and ", Assert.Single(plan.Choices, c => c.Step.Key == Key).Question, StringComparison.Ordinal);
            Builds(plan.Text);
            Assert.Equal(plan.Text, Plan(plan.Text, asWritten).Text);
        }
    }

    [Fact]
    public void A_pan_that_no_single_value_keeps_gets_the_word_or_0_with_the_new_sound()
    {
        string old = Song("  pan wobble(2)\n", Gm + Piano), kept = Plan(old).Text, written = Plan(old, asWritten: true).Text;
        Assert.Contains("  pan wobble(2)\n", kept, StringComparison.Ordinal);
        Assert.Contains("level-curves ample-legacy-v0.3.1", kept, StringComparison.Ordinal);
        Assert.Contains("  pan 0\n", written, StringComparison.Ordinal);
        Builds(kept);
        Builds(written);
    }

    [Fact]
    public void A_volume_that_is_no_curve_is_not_sent_when_a_synth_reads_its_controller()
    {
        // 0 dB would be controller 7 at 127, and the source cc7 had no value
        const string synth = "synth lead at 1 for 1 {\n  osc 1 { wave saw }\n  mod 1 { from cc7  to filter1.cutoff  amount 50 }\n  from tune.notes -> notes\n}\n";
        Assert.Contains("  volume \"\"\n", Plan(Song("  volume wobble(2)\n", synth)).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pan wobble(2)", "such as pan auto(1:-50, 2:50)")]
    [InlineData("modwheel wobble(2)", "such as modwheel auto(1:0, 2:100)")]
    [InlineData("cc \"74=wobble(2)\"", "'74=wobble(2)'. The curves are auto, lfo, env, random and walk: write one, such as 74=auto(1:0, 2:127)")]
    [InlineData("cc \"74=random(1, 0, 127)\"", "Write 74=random(0.5, 0, 127, seed=7)")]
    public void Ample_4_refuses_it_and_an_older_song_has_the_note(string line, string says)
    {
        Diagnostic error = Assert.Single(Parse(Song($"  {line}\n", Piano, 4)).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(("AMP5506", 5), (error.Code, error.Line));
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
        AmpleDocument old = Parse(Song($"  {line}\n", Piano));
        Assert.DoesNotContain(old.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Single(old.Diagnostics, d => d.Code == "AMP1157");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void What_nobody_plays_is_named(int version)
    {
        // a tracker plays no level; a piano plays no modwheel (L012)
        Assert.Equal(
            ["\"mod\" (tracker) does not play the volume of \"tune\".", "\"mod\" (tracker) does not play the pan of \"tune\"."],
            Parse(Song("  volume -6\n  pan 20\n  modwheel 50\n", Tracker, version)).Diagnostics.Where(d => d.Code == "AMP1157").Select(d => d.Message));
        Assert.Contains(Parse(Song("  modwheel random(0.25, 0, 100, seed=3)\n", Piano, version)).Diagnostics, d => d.Code == "L012");
        Assert.DoesNotContain(Parse(Song("  volume -6\n  pan 20\n", Piano, version)).Diagnostics, d => d.Code is "AMP1157" or "L012");
    }

    [Theory]
    [InlineData("  pan random(0.25, -50, 50, seed=1)", true)]
    [InlineData("  cc \"1=40 74=wobble(2)\"", true)]
    [InlineData("  sustain wobble(2)", true)]
    [InlineData("  cc \"74=auto(1:0, 2:127)\"", false)]
    [InlineData("  pan auto(1:-50, 2:50)", false)]
    public void The_look_at_the_text_finds_every_case(string line, bool expected) => Assert.Equal(expected, ClipLevels.MayHaveDrawn([line]));
}
