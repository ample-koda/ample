namespace Ample.Language.Tests;

/// <summary>The parameters of one input of a mixer, a bus or a send (gain2, pan2, level2): what the parser says of them.</summary>
public sealed class MixChannelsTests
{
    private static AmpleDocument Parse(string mixer) => Parser.Parse("composition \"t\" { ample 4  tempo 120  master-seed 5 }\n\nsynth s {\n}\n\n" + mixer, Corpus.Spec);

    [Theory]
    [InlineData("mixer m {\n  gain9 -6 dB\n  from s.audio -> audio1\n}\n", true)]
    [InlineData("mixer m {\n  inputs 9\n  gain9 -6 dB\n  from s.audio -> audio1\n}\n", false)]
    [InlineData("mixer m {\n  gain4 auto(1:0, 5:-6)\n  from s.audio -> audio1\n}\n", false)]
    [InlineData("mixer m {\n  pan6 auto(1:0, 5:-6)\n  from s.audio -> audio6\n}\n", false)]   // a cable goes to input 6
    [InlineData("send m {\n  level3 -6 dB\n  from s.audio -> audio1\n}\n", false)]
    public void An_input_that_is_not_there_gives_a_warning_and_no_error(string mixer, bool warns)
    {
        AmpleDocument doc = Parse(mixer);
        Assert.Equal(warns, doc.Diagnostics.Any(d => d.Code == "AMP2120" && d.Severity == Severity.Warning));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP2003");
    }

    [Theory]
    [InlineData("mixer m {\n  gain513 0\n}\n")]
    [InlineData("send m {\n  level5 0\n}\n")]
    [InlineData("send m {\n  gain1 0\n}\n")]
    public void A_name_that_no_input_has_is_unknown_and_the_hint_stays_short(string mixer)
    {
        Diagnostic unknown = Parse(mixer).Diagnostics.Single(d => d.Code == "AMP2003");
        Assert.DoesNotContain("gain7", unknown.Hint ?? string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("mixer", "gain1")]
    [InlineData("bus", "pan1")]
    [InlineData("send", "level1")]
    public void A_control_moves_one_input_by_a_cable_or_an_expression(string type, string name)
    {
        const string Sweep = "curve sweep {\n  value auto(1:0, 5:1000)\n}\n\n";
        AmpleDocument cable = Parse(Sweep + $"{type} m {{\n  from s.audio -> audio1\n  from sweep.level -> {name}\n}}\n"),
            expression = Parse(Sweep + $"{type} m {{\n  {name} -12 + 6 * sweep.level\n  from s.audio -> audio1\n}}\n");
        foreach (AmpleDocument doc in new[] { cable, expression })
        {
            Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
            BlockNode m = doc.Blocks.Single(b => b.Name == "m");
            Assert.True(MixChannels.Steered(m, name));
            Assert.False(MixChannels.Steered(m, name.Replace('1', '2')));
        }
    }

    [Fact]
    public void The_first_value_of_a_curve()
    {
        Assert.Equal("-4", MixChannels.FirstOfCurve("auto(1:-4 dB, 9:-12 dB)"));
        Assert.Equal("-18", MixChannels.FirstOfCurve("lfo(2, -18, 0)"));
        Assert.Equal("-60", MixChannels.FirstOfCurve("env(1, 1, 2, 1, -60, -3)"));
        Assert.Null(MixChannels.FirstOfCurve("-6 dB"));
    }
}
