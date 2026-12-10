using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>The States of a game score in the native Studio: the same level rules as the web (0 to 1, a layer and a state that exist, hundredths,
/// 0 takes the level away), and the new text is still a valid score.</summary>
public sealed class GameScoreLevelsTests
{
    private const string Score = """
        {
          "version": 1,
          "name": "demo-score",
          "song": "songs/score.amplet",
          "loopFromBar": 1,
          "loopBars": 2,
          "initialState": "calm",
          "layers": [
            { "id": "pad", "block": "pad" },
            { "id": "bass", "block": "bass" }
          ],
          "states": [
            { "id": "calm", "levels": { "pad": 1 } },
            { "id": "tension", "levels": { "pad": 1, "bass": 0.8 } }
          ],
          "transitions": { "default": { "quantize": "bar", "fadeBars": 1 } }
        }
        """;

    private static GameScoreDefinition Parse(string text)
    {
        Assert.True(GameScoreDefinition.TryParse(text, out GameScoreDefinition? d, out IReadOnlyList<string> problems), string.Join(" ", problems));
        return d!;
    }

    [Fact]
    public void A_level_is_written_rounded_to_hundredths_and_the_score_stays_valid()
    {
        (string? text, string? error) = GameScoreLevels.WithLevel(Score, "calm", "bass", 0.456);
        Assert.Null(error);
        Assert.Equal(0.46, GameScoreLevels.LevelOf(Parse(text!), "calm", "bass"));
        Assert.Equal(1, GameScoreLevels.LevelOf(Parse(text!), "calm", "pad"));
        Assert.EndsWith("}\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Zero_takes_the_level_away()
    {
        (string? text, _) = GameScoreLevels.WithLevel(Score, "tension", "bass", 0);
        GameScoreDefinition d = Parse(text!);
        Assert.False(d.States.Single(s => s.Id == "tension").Levels.ContainsKey("bass"));
    }

    [Theory]
    [InlineData("nowhere", "pad", 0.5)]
    [InlineData("calm", "nobody", 0.5)]
    [InlineData("calm", "pad", 1.5)]
    [InlineData("calm", "pad", -0.1)]
    [InlineData("calm", "pad", double.NaN)]
    public void A_level_outside_the_rules_is_refused(string state, string layer, double value)
    {
        (string? text, string? error) = GameScoreLevels.WithLevel(Score, state, layer, value);
        Assert.Null(text);
        Assert.NotNull(error);
    }

    [Fact]
    public void A_broken_score_is_not_rewritten()
    {
        (string? text, string? error) = GameScoreLevels.WithLevel("{ \"name\": ", "calm", "pad", 0.5);
        Assert.Null(text);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("0.5", 0.5)]
    [InlineData("0,5", 0.5)]
    [InlineData("50 %", 0.5)]
    [InlineData("", 0.0)]
    public void A_typed_level_is_read(string typed, double expected) => Assert.Equal(expected, GameScoreLevels.Read(typed));

    [Theory]
    [InlineData("half")]
    [InlineData("1e400")]
    public void A_typed_level_that_is_no_number_is_null(string typed) => Assert.Null(GameScoreLevels.Read(typed));
}
