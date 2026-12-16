using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>An instrument whose gain curve Build applies after the render has no live twin: its take plays, so live and Build sound the same.</summary>
public sealed class LiveGainCurveTests
{
    private const string Notes = "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1,\"pitch\":60,\"velocity\":100}]}";

    private static BlockNode Block(string type, string gain) =>
        EngineRig.Parse(PulseSegmentPlannerTests.Header() + $"{type} inst at 1 for 4 {{\n  gain {gain}\n}}\n").Blocks.Single(b => b.Name == "inst");

    [Theory]
    [InlineData("piano")]
    [InlineData("bass")]
    [InlineData("sampler")]
    [InlineData("gm")]
    public void A_gain_curve_sends_the_instrument_to_its_take_and_a_plain_gain_does_not(string type)
    {
        BlockNode curved = Block(type, "auto(1:-20, 3:0)");
        Assert.Contains("gain", StreamingInstruments.TakeReason(curved, Path.GetTempPath()), StringComparison.Ordinal);
        byte[] notes = System.Text.Encoding.UTF8.GetBytes(Notes);
        Assert.Null(StreamingInstruments.Create(curved, EngineRig.Spec.Templates[type], notes, Ample.Testing.TwinTimings.Sixteen(1, 88200, 44100, 44100), 4, 1, Path.GetTempPath()));
        Assert.Null(StreamingInstruments.TakeReason(Block(type, "-3"), Path.GetTempPath()));
    }

    [Theory]
    [InlineData("piano")]
    [InlineData("bass")]
    public void A_plain_gain_keeps_the_live_twin(string type)
    {
        byte[] notes = System.Text.Encoding.UTF8.GetBytes(Notes);
        Assert.NotNull(StreamingInstruments.Create(Block(type, "-3"), EngineRig.Spec.Templates[type], notes, Ample.Testing.TwinTimings.Sixteen(1, 88200, 44100, 44100), 4, 1, Path.GetTempPath()));
    }
}
