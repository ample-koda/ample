using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The curves of the effect panels, twin of web/lib/studio-math.js.</summary>
public sealed class EffectMathTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "effect-math";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["normalize"] = a => TwinVectors.Of(EffectMath.Normalize(a.Num("value"), a.Num("min"), a.Num("max"), a.Flag("log"))),
        ["denormalize"] = a => TwinVectors.Of(EffectMath.Denormalize(a.Num("position"), a.Num("min"), a.Num("max"), a.Flag("log"))),
        ["compressorOutput"] = a => TwinVectors.Of(EffectMath.CompressorOutput(a.Num("input"), a.Num("threshold"), a.Num("ratio"))),
        ["biquad"] = a => TwinVectors.Of(EffectMath.BiquadMagnitude(
            a.Word("type"), a.Num("frequency"), a.Num("cutoff"), a.Num("q", Math.Sqrt(0.5)), a.Num("gain"), a.Num("rate", 48000))),
        ["filterPasses"] = a => EffectMath.FilterPasses(a.Text("slope")),
        ["equalizer"] = a => TwinVectors.Of(EffectMath.EqualizerResponse(a.Num("frequency"), a.Fields("values"))),
        ["band"] = a => EffectMath.BandOf(a.Fields("values"), a.Whole("index")) is var b
            ? new JsonObject { ["enabled"] = b.Enabled, ["type"] = b.Type, ["hz"] = b.Hz, ["gain"] = b.Gain, ["q"] = b.Q } : null,
        ["peq"] = a => TwinVectors.Of(EffectMath.PeqResponse(a.Num("frequency"), a.Fields("values"))),
        ["duckGain"] = a => TwinVectors.Of(EffectMath.DuckGain(a.Num("step"), a.Word("pattern"), a.Num("depth"), a.Num("release"))),
        ["releaseInSteps"] = a => TwinVectors.Of(EffectMath.ReleaseInSteps(a.Num("release"), a.Num("tempo"), a.Num("beatsPerBar"), a.Whole("steps", 16))),
        ["distortion"] = a => TwinVectors.Of(EffectMath.DistortionSample(a.Num("input"), a.Num("drive"), a.Word("mode"))),
        ["delayTap"] = a => TwinVectors.Of(EffectMath.DelayTapGain(a.Num("feedback"), a.Whole("tap"))),
        ["estimatedRt60"] = a => TwinVectors.Of(EffectMath.EstimatedRt60(a.Num("size"), a.Num("decay"))),
    };
}
