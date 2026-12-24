using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The vowel pad and the knobs of the Delay Llama, twin of web/lib/llama-pad.mjs.</summary>
public sealed class LlamaPadTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "llama-pad";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["vowel"] = a => TwinVectors.Of(LlamaPad.VowelOf(a.Text("value"))),
        ["mouth"] = a => TwinVectors.Of(LlamaPad.MouthOf(a.Text("value"))),
        ["isCurve"] = a => LlamaPad.IsCurve(a.Text("value")),
        ["set"] = a => TwinVectors.List(
            LlamaPad.SetValues(a["at"].Num("vowel"), a["at"].Num("mouth"), a["now"].Text("vowel"), a["now"].Text("mouth")),
            v => new JsonObject { ["name"] = v.Name, ["value"] = v.Value }),
        ["knobValue"] = a => TwinVectors.Of(LlamaPad.KnobValue(a.Text("value"), a.Num("fallback"))),
        ["knobText"] = a => LlamaPad.KnobText(a.Num("value"), a.Word("unit")),
        ["curve"] = a => LlamaPad.CurveText(
            [.. a.Items("points", p => new PadPoint(p.Num("t"), p.Num("vowel"), p.Num("mouth")))],
            a.Word("key") == "vowel", a.Num("firstBar"), a.Num("tempo"), a.Num("beatsPerBar", 4)),
    };
}
