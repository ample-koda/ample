using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Tests.Twins;

namespace Ample.Serendipity.Tests;

/// <summary>Which scale a song has for the keys, and its number on a Launchkey. The same cases are in web/lib/test/scales.test.mjs.</summary>
public sealed class RollScaleOfSongTests
{
    [Theory]
    [InlineData("a:minor", "none", null, "a:minor")]
    [InlineData("a:minor", "a:minor", null, "a:minor")]
    [InlineData("a:minor", "c:major", null, null)]
    [InlineData("a:minor", "c:major", "two", "c:major")]
    [InlineData("a:minor", "none", "two", "a:minor")]
    [InlineData("none", "none", "one", null)]
    public void The_chosen_clip_counts_first_and_clips_that_differ_give_none(string one, string two, string? chosen, string? expected)
    {
        string text = $"composition \"s\" {{ ample 3  tempo 120  master-seed 1 }}\n\nmidi-clip one {{\n  scale \"{one}\"\n}}\n\nmidi-clip two {{\n  scale \"{two}\"\n}}\n";
        Assert.Equal(expected, RollScale.OfSong(Parser.Parse(text, TwinSong.Spec), chosen)?.Text);
    }

    [Fact]
    public void Every_scale_of_the_language_except_chromatic_has_a_number_of_its_own_on_the_device()
    {
        List<int> numbers = [.. RollScale.Ids.Where(id => id != "chromatic").Select(id => LaunchkeyProtocol.ScaleNumber(id)!.Value)];
        Assert.Equal(numbers.Count, numbers.Distinct().Count());
        Assert.Null(LaunchkeyProtocol.ScaleNumber("chromatic"));
    }
}
