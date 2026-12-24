using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Audio.Tests;

/// <summary>
/// Live playback (Fuse, Pulse) of a parameter that <see cref="RoomCurves"/> governs: with a curve on it the effect has no live twin and plays from its take,
/// so live plays what the build made (the curve from ample 4, or the old reading with curves ample-legacy-v0.3.0). A twin that read the value as a number
/// would play the ample 3 sound in every version: this test fails when one is added without the rule.
/// </summary>
public sealed class RoomCurvesLiveTests
{
    private static Func<string, string> Params(params (string Name, string Value)[] values) =>
        name => values.FirstOrDefault(v => v.Name == name).Value ?? string.Empty;

    public static TheoryData<string, string, string> Curves()
    {
        TheoryData<string, string, string> data = [];
        foreach (string type in RoomCurves.Types.Order(StringComparer.Ordinal))
        {
            foreach (string name in RoomCurves.Parameters(type))
            {
                data.Add(type, name, "auto(1:20, 2:90)");
                data.Add(type, name, "auto(0s:20, 2s:90)");
                if (name == "mix") data.Add(type, name, "fadein(1, 2)");
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Curves))]
    public void A_curve_on_a_parameter_of_the_rule_plays_from_the_take(string type, string name, string curve)
    {
        foreach (string word in new[] { string.Empty, RoomCurves.Follow, RoomCurves.Legacy })
        {
            Func<string, string> text = Params((name, curve), ("curves", word));
            Assert.Null(StreamingEffects.Create(type, text, 44100, 2));
        }
    }

    [Theory]
    [InlineData("delay")]
    [InlineData("reverb")]
    [InlineData("distortion")]
    public void Without_a_curve_the_effect_stays_live(string type)
    {
        Assert.Contains(type, RoomCurves.Types);
        Assert.NotNull(StreamingEffects.Create(type, Params(("curves", RoomCurves.Legacy)), 44100, 2));
    }
}
