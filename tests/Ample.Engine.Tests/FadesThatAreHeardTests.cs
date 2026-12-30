using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The list of values that follow a fade (<see cref="FadeTargets"/>, what the check says with AMP2265) is what the build does: two fades of another length sound different
/// there and nowhere else. Every value of every effect that can take a curve is built.
/// </summary>
public sealed class FadesThatAreHeardTests
{
    /// <summary>Not built here, each with its reason.</summary>
    private static readonly Dictionary<string, string> NotBuilt = new(StringComparer.Ordinal)
    {
        ["chop"] = "the example cuts at bars this sound has not",
        ["talkbox"] = "it needs the voice of a speech block",
    };

    public static TheoryData<string, int> Types()
    {
        TheoryData<string, int> data = [];
        foreach (string type in FloatEveryEffectTests.TypeNames().Append("volume").Append("bus").Distinct().Where(t => t != "macro" && !NotBuilt.ContainsKey(t)).Order(StringComparer.Ordinal))
        {
            data.Add(type, 1);
            data.Add(type, 4);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Types))]
    public async Task The_build_follows_a_fade_where_the_list_says_so_and_nowhere_else(string type, int version)
    {
        List<string> heard = [], listed = [];
        foreach (string name in EngineRig.Spec.Templates[type].ParameterSpecs.Keys.Where(n => CurveParameters.IsParameter(type, n)))
        {
            if (FadeTargets.Follows(type, name)) listed.Add(name);
            float[]? slow = await BuiltAsync(type, name, "fadein(1, 1.5s)", version), quick = await BuiltAsync(type, name, "fadein(1, 0.4s)", version);
            if (slow is not null && !slow.SequenceEqual(quick!)) heard.Add(name);
        }

        Assert.Equal(listed.Order(StringComparer.Ordinal), heard.Order(StringComparer.Ordinal));
    }

    // null: the build refuses a fade there (AMP5371), so none is heard
    private static async Task<float[]?> BuiltAsync(string type, string name, string fade, int version)
    {
        BlockNode block = LiveCurvesAreTheBuildTests.Block(type, name, "1");
        int at = block.Parameters.FindIndex(p => p.Name == name);
        block.Parameters[at] = block.Parameters[at] with { Value = fade };
        try
        {
            bool floats = version == 4;
            LiveTwinRig.Place place = new(version, floats, LiveCurvesAreTheBuildTests.Frames, 1);
            return (await LiveTwinRig.BuildAsync(block, place, LiveCurvesAreTheBuildTests.SoundOf(type, floats))).Left;
        }
        catch (AmpleException e) when (e.Message.Contains("fade", StringComparison.Ordinal))
        {
            return null;
        }
    }
}
