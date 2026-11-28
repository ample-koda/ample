namespace Ample.Language.Tests;

/// <summary>A decimal on a parameter that only takes whole numbers is said (AMP2100); a value that keeps decimals is quiet.</summary>
public sealed class WholeParameterTests
{
    private static int Warnings(string block, string line)
    {
        string song = "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n" +
            "click a at 1 for 1 {\n  per_beat 1\n}\n" +
            block + " fx {\n  " + line + "\n  from a.audio -> in\n}\n";
        return Parser.Parse(song, Corpus.Spec).Diagnostics.Count(d => d.Code == "AMP2100");
    }

    [Theory]
    [InlineData("bitcrusher", "bits 8.5", 1)]
    [InlineData("phaser", "stages 4.5", 1)]
    [InlineData("phaser", "stages 4", 0)]
    [InlineData("phaser", "mix 40.5", 0)]
    [InlineData("compressor", "ratio 1.5", 0)]
    public void Only_a_whole_number_parameter_warns(string block, string line, int expected) => Assert.Equal(expected, Warnings(block, line));
}
