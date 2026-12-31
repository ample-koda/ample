namespace Ample.Language.Tests;

/// <summary>
/// The drum helpers read and write the grids of the song's version (issue 1837): an ample 1 song reads x7 as two steps, so its voice lines, the check and the
/// editors must too; web/lib/test/drum-helpers-version.test.mjs is the twin.
/// </summary>
public sealed class DrumHelpersVersionTests
{
    private const string Song1 =
        "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\ndrums d at 1 for 1 {\n  kit ample-legacy-v0.1.32\n  pattern \"kick:x7x.\"\n  snare = kick | reverse()\n  hat = grid(\"x7..\")\n}\n";

    [Fact]
    public void An_ample_1_pattern_is_read_and_written_as_ample_1()
    {
        List<(string, string, int)> lines = [("snare", "kick | reverse()", 0)];
        Assert.Equal("kick:x7x. snare:.x7x", DrumHelpers.Effective("kick:x7x.", lines, 4, 4, out List<(string Voice, int Line, string Error)> errors, 1));
        Assert.Empty(errors);
        Assert.Equal("kick:x7x. snare:.xx7", DrumHelpers.Effective("kick:x7x.", lines, 4, 4, out _));   // ample 2: x7 is one step
    }

    [Fact]
    public void A_grid_in_a_voice_line_is_read_as_ample_1()
    {
        Assert.Equal("..7x", DrumHelpers.Evaluate("grid(\"x7..\") | reverse()", 4, 4, version: 1).Grid);
        Assert.Equal("f5..", DrumHelpers.Evaluate("grid(\"f5..\")", 4, 4, version: 1).Grid);
        Assert.Equal("..x7", DrumHelpers.Evaluate("grid(\"x7..\") | reverse()", 4, 4).Grid);
    }

    [Fact]
    public void A_strength_is_written_as_the_digit_of_ample_1()
    {
        Assert.Equal("7.7.", DrumHelpers.Evaluate("grid(\"x.x.\") | strength(7)", 4, 4, version: 1).Grid);
        Assert.Equal("x7.x7.", DrumHelpers.Evaluate("grid(\"x.x.\") | strength(7)", 4, 4).Grid);
    }

    // review of #2021 (P1-1): only trim had sections in 0.1.32, so a block with sections was written for the new readings and no ample 1 step touches it
    [Fact]
    public void A_drums_block_with_sections_in_an_ample_1_song_is_read_as_ample_2()
    {
        const string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\ndrums d at 1 for 1 {\n  voice kick { preset 808-kick }\n  pattern \"kick:x7x.\"\n}\n";
        using (SyntaxGate.Use(SyntaxGate.Implemented))
        {
            AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
            BlockNode block = doc.Blocks.Single();
            Assert.NotEmpty(block.Sections);
            Assert.False(AmpleVersions.HasOldShape(block));
            // no ample 1 step touches it; the later steps write the maths of ample 1 and 2 (#2515) and the peaks of its voices up to ample 3
            BlockNode upgraded = AmpleVersions.UpgradeBlock(block, 1);
            Assert.Equal(block.Parameters, upgraded.Parameters.Where(p => p.Name is not ("math" or VoicePeaks.Parameter)));
            Assert.Equal(MathReading.Legacy, upgraded.Parameters.Single(p => p.Name == "math").Value);
            Assert.Equal(VoicePeaks.Legacy, upgraded.Parameters.Single(p => p.Name == VoicePeaks.Parameter).Value);
            // the ample 1 warning stays, and says that a block reads differently: its voices keep their peaks from ample 4 on
            Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1133" && d.Message.Contains("read differently", StringComparison.Ordinal));
            Assert.Equal(AmpleVersions.SectionsSince, AmpleVersions.OfBlock(block, 1));
        }
    }

    [Fact]
    public void The_build_plays_the_steps_the_ample_1_song_wrote()
    {
        AmpleDocument doc = Parser.Parse(Song1, Corpus.Spec);
        BlockNode built = AmpleVersions.ForBuild(doc).Blocks.Single();
        Assert.Equal("= grid(\"xx7..\")", built.Parameters.Single(p => p.Name == "hat").Value.Trim());
        string pattern = DrumHelpers.PatternOf(built, built.Parameters.Single(p => p.Name == "pattern").Value, 4, 4);
        string asWritten = DrumHelpers.PatternOf(doc.Blocks.Single(), doc.Blocks.Single().Parameters.Single(p => p.Name == "pattern").Value, 4, 4, 1);
        Assert.Equal(DrumGrid.UpgradeGrids(asWritten), pattern);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP2102");
    }
}
