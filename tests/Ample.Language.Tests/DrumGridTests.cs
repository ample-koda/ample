namespace Ample.Language.Tests;

/// <summary>AMP2095: the steps of a drum grid fill whole bars.</summary>
public sealed class DrumGridTests
{
    internal static IReadOnlyList<Diagnostic> Check(string pattern, string steps = "")
    {
        string stepsLine = steps.Length > 0 ? "  steps " + steps + "\n" : string.Empty;
        string song = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\ndrums beat at 1 for 4 {\n  kit builtin\n  pattern " + pattern + "\n" + stepsLine
            + "}\n\nmaster out {\n  from beat.audio -> audio\n}\n";
        return Parser.Parse(song, Corpus.Spec).Diagnostics;
    }

    [Theory]
    [InlineData("kick:x...")]                                        // 4 steps repeat four times in a bar
    [InlineData("kick:x.......")]                                    // 8
    [InlineData("kick:x...............")]                            // 16: one bar
    [InlineData("kick:x............... snare:........x.......")]    // 16 and 16
    [InlineData("kick:x...............................")]            // 32: two bars
    [InlineData("kick:x...x...x...x...@l-3,p-20")]
    [InlineData("kick:x?30%...r3...x7<...f...")]                     // NT11: 16 steps of more than one character
    [InlineData("hat:x?x?x?x?")]                                    // NT11: 4 steps                   // the options of a voice are not steps
    public void A_grid_that_fits_the_bar_is_not_reported(string pattern)
    {
        Assert.DoesNotContain(Check(pattern), d => d.Code == "AMP2095");
    }

    [Theory]
    [InlineData("kick:x...x...x...x...x...")]                        // 20 steps
    [InlineData("kick:x.......x....... snare:....x...x")]
    [InlineData("kick:x?x?x")]                                      // NT11: 3 steps, not 5 characters            // the second voice has 9
    public void A_grid_that_does_not_fit_the_bar_is_reported(string pattern)
    {
        Assert.Contains(Check(pattern), d => d.Code == "AMP2095" && d.Severity == Severity.Warning);
    }

    [Fact]
    public void A_pattern_name_has_no_grid_to_check()
    {
        Assert.DoesNotContain(Check("beat-A"), d => d.Code == "AMP2095");
    }

    [Theory]
    [InlineData("kick:x.......", "8")]                  // 8 steps in a bar of 8
    [InlineData("kick:x...............", "8")]          // 16 steps are two bars of 8
    [InlineData("kick:x...x...", "32")]                 // 8 steps repeat four times in a bar of 32
    public void A_grid_is_checked_against_the_steps_of_the_block(string pattern, string steps)
    {
        Assert.DoesNotContain(Check(pattern, steps), d => d.Code == "AMP2095");
    }

    [Theory]
    [InlineData("kick:x...x...x...x...", "12")]         // 16 steps do not fill bars of 12
    [InlineData("kick:x.......", "5")]                  // 8 steps do not divide a bar of 5
    public void A_grid_that_does_not_fit_the_steps_of_the_block_is_reported(string pattern, string steps)
    {
        Assert.Contains(Check(pattern, steps), d => d.Code == "AMP2095" && d.Severity == Severity.Warning);
    }
}

/// <summary>A text from outside (a Remix visitor) must cost time in proportion to its length, not to its square.</summary>
public sealed class DrumGridTimeTests
{
    [Fact]
    public void One_very_long_word_in_a_drum_pattern_is_read_in_linear_time()
    {
        string song = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\ndrums beat at 1 for 4 {\n  kit builtin\n  pattern " + new string('a', 200_000) + "\n}\n";
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        _ = Parser.Parse(song, Corpus.Spec).Diagnostics;
        // test-pattern-ok: a liveness bound: linear against quadratic time on one long word is seconds against minutes; 5 s is not a budget
        Assert.True(clock.ElapsedMilliseconds < 5_000, $"took {clock.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData("hat:x?30x?x?x?")]
    [InlineData("hat:x?5")]
    public void A_chance_without_its_percent_sign_is_an_error(string pattern)
    {
        Diagnostic d = Assert.Single(DrumGridTests.Check(pattern), d => d.Code == "AMP2105");
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("percent sign", d.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(DrumGridTests.Check(pattern.Replace("?30", "?30%", StringComparison.Ordinal).Replace("?5", "?5%", StringComparison.Ordinal)), d => d.Code == "AMP2105");
    }
}
