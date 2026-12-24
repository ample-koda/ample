namespace Ample.Language.Tests;

/// <summary>
/// The float path of a delay and a reverb follows the curves on time, feedback, size and decay from ample 4 (owner, 2026-12-20); ample 3 played the
/// block's default value there. The <c>curves</c> line chooses per block, and the step from ample 3 writes the old reading where it was heard.
/// </summary>
public sealed class RoomCurvesTests
{
    private const string Head3 = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\n";
    private const string Head4 = "composition \"x\" { ample 4  tempo 100  master-seed 1 }\n\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static BlockNode Block(string text, string name) => Parse(text).Blocks.Single(b => b.Name == name);

    private static string? Curves(BlockNode b) => b.Parameters.LastOrDefault(p => p.Name == "curves")?.Value.Trim().Trim('"');

    private static string Reverb(string lines) => "reverb r {\n  mix 40 %\n" + lines + "}\n";

    [Theory]
    [InlineData("", 3, false)]
    [InlineData("", 4, true)]
    [InlineData("  curves ample-legacy-v0.3.0\n", 4, false)]
    [InlineData("  curves \"AMPLE-LEGACY-V0.3.0\" # keep\n", 5, false)]
    [InlineData("  curves follow\n", 3, true)]
    [InlineData("  curves follow # the new sound\n", 4, true)]
    public void A_block_follows_its_curves_by_its_own_word_else_by_its_version(string line, int version, bool follows)
    {
        Assert.Equal(follows, RoomCurves.Follows(Block(Head4 + Reverb("  size auto(1:20, 2:90)\n" + line), "r"), version));
    }

    [Theory]
    [InlineData("  size auto(1:20, 2:90)\n", true)]
    [InlineData("  decay lfo(1/4, 30, 80)\n", true)]
    [InlineData("  size 70\n  decay 60\n", false)]
    public void A_curve_is_an_auto_lfo_or_env_on_a_room_parameter(string lines, bool curve)
    {
        Assert.Equal(curve, RoomCurves.HasCurve(Block(Head4 + Reverb(lines), "r")));
    }

    [Fact]
    public void Migrating_an_ample_3_song_writes_the_old_reading_into_a_delay_and_a_reverb_with_a_curve()
    {
        string song = Head3
            + Reverb("  size auto(1:20, 2:90)\n")
            + "delay d {\n  time auto(1:80, 2:300)\n}\n\n"
            + "reverb plain {\n  size 70\n}\n\n"
            + "delay chosen {\n  feedback auto(1:20, 2:70)\n  curves follow\n}\n";
        SongMigrationPlan plan = AmpleMigration.Plan(song, Corpus.Spec);
        Assert.Equal(RoomCurves.Legacy, Curves(Block(plan.Text, "r")));
        Assert.Equal(RoomCurves.Legacy, Curves(Block(plan.Text, "d")));
        Assert.Null(Curves(Block(plan.Text, "plain")));                     // no curve: it sounds the same either way
        Assert.Equal(RoomCurves.Follow, Curves(Block(plan.Text, "chosen")));  // its own word stays
        Assert.DoesNotContain(Parse(plan.Text).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(plan.Choices, c => c.Block == "r" && c.Step.Choice && !c.NewSound);
        Assert.DoesNotContain(plan.Choices, c => c.Block is "plain" or "chosen");
    }

    [Theory]
    [InlineData("  mix auto(1:20, 2:90)\n", true)]
    [InlineData("  mix auto(0s:20, 2s:90)\n", true)]
    [InlineData("  mix fadein(1, 2)\n", true)]
    [InlineData("  mix 40 %\n  drive auto(1:6, 2:24)\n", false)]   // a drive curve is followed on both paths
    public void A_distortion_has_a_curve_on_its_mix_only(string lines, bool curve)
    {
        Assert.Equal(curve, RoomCurves.HasCurve(Block(Head4 + "distortion x {\n" + lines + "}\n", "x")));
    }

    [Fact]
    public void Migrating_an_ample_3_song_writes_the_old_reading_into_a_distortion_with_a_mix_curve_with_or_without_sections()
    {
        string song = Head3
            + "distortion plain {\n  mix auto(1:20, 2:90)\n}\n\n"
            + "distortion model {\n  mix fadeout(2, 1)\n  saturation { model ample }\n}\n\n"
            + "distortion still {\n  mix 40 %\n  drive auto(1:6, 2:24)\n}\n";
        SongMigrationPlan plan = AmpleMigration.Plan(song, Corpus.Spec);
        Assert.Equal(RoomCurves.Legacy, Curves(Block(plan.Text, "plain")));
        Assert.Equal(RoomCurves.Legacy, Curves(Block(plan.Text, "model")));   // model ample runs the plain options, so its mix took the same path
        Assert.Null(Curves(Block(plan.Text, "still")));
        Assert.DoesNotContain(Parse(plan.Text).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Taking_the_new_sound_writes_no_word()
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Head3 + Reverb("  size auto(1:20, 2:90)\n"), Corpus.Spec, newSound: _ => true);
        Assert.Null(Curves(Block(plan.Text, "r")));
        Assert.True(RoomCurves.Follows(Block(plan.Text, "r"), 4));
    }

    [Fact]
    public void A_block_with_sections_gets_no_word()
    {
        BlockNode sectioned = Block(Head3 + "delay d {\n  time auto(1:80, 2:300)\n  echo { mode stereo  left 10 ms  right 25 ms }\n}\n", "d");
        Assert.Same(sectioned, RoomCurves.KeepLegacy(sectioned));
    }

    [Fact]
    public void The_build_carries_an_ample_3_song_with_the_old_reading()
    {
        AmpleDocument carried = AmpleVersions.ForBuild(Parse(Head3 + Reverb("  size auto(1:20, 2:90)\n")));
        Assert.Equal(RoomCurves.Legacy, Curves(carried.Blocks.Single(b => b.Name == "r")));
    }

    [Theory]
    [InlineData("follow", false)]
    [InlineData("ample-legacy-v0.3.0", false)]
    [InlineData("folow", true)]
    public void The_curves_line_takes_its_two_words_only(string word, bool refused)
    {
        AmpleDocument doc = Parse(Head4 + Reverb("  size auto(1:20, 2:90)\n  curves " + word + "\n"));
        Assert.Equal(refused, doc.Diagnostics.Any(d => d.Code == "AMP2104"));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error && d.Code != "AMP2104");
    }
}
