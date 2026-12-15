using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>#2515: a block plays its own math word, else the one of its version, and never the template's default.</summary>
public sealed class MathWordTests
{
    private static BlockNode Block(string? math)
    {
        string song = "composition \"x\" { ample 3  tempo 120 }\n\npitch p {\n  semitones 2\n" + (math is null ? string.Empty : "  math " + math + "\n") + "}\n";
        using (SyntaxGate.Use(SyntaxGate.Implemented)) return Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "p");
    }

    [Fact]
    public void A_block_plays_its_own_word_else_the_one_of_its_version()
    {
        Assert.Equal(MathReading.Exact, MathReading.WordOf(Block(null), 3));
        Assert.Equal(MathReading.Legacy, MathReading.WordOf(Block(null), 2));
        Assert.Equal(MathReading.Exact, MathReading.WordOf(Block("exact"), 2));
        Assert.Equal(MathReading.Legacy, MathReading.WordOf(Block("ample-legacy-v0.2.2"), 3));
        Assert.True(SampleMath.Of(Block(null), 3).Exact);
        Assert.False(SampleMath.Of(Block(null), 2).Exact);
    }

    [Theory]
    [InlineData(2, null, "ample-legacy-v0.2.2")]
    [InlineData(3, null, "exact")]
    [InlineData(3, "ample-legacy-v0.2.2", "ample-legacy-v0.2.2")]
    public void The_planner_answers_math_with_the_resolved_word_never_the_template_default(int ample, string? math, string expected)
    {
        string song = $"composition \"x\" {{ ample {ample}  tempo 120 }}\n\nsynth s at 1 for 2 {{\n  wave sine\n}}\n\npitch p {{\n  semitones 2\n"
            + (math is null ? string.Empty : "  math " + math + "\n") + "  from s.audio -> audio\n}\n\nmaster m {\n  from p.audio -> audio\n}\n";
        AmpleDocument doc = EngineRig.Parse(song);
        SegmentPlanner planner = new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal), 2, long.MaxValue / 4);
        Assert.Equal(expected, planner.Text(planner.Block("p"))("math"));
    }
}
