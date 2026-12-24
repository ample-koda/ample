using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The movement of a knob as a curve, twin of web/lib/knob-curve.mjs.</summary>
public sealed class KnobCurveTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "knob-curve";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["movement"] = a => TwinVectors.List(KnobCurve.Movement(a.Items("moves", m => new KnobMove(m.Num("bar"), m.Num("value"))), Range(a)), Point),
        ["spliced"] = a => TwinVectors.List(KnobCurve.Spliced(a["had"] is null ? null : Points(a, "had"), Points(a, "points"), Range(a)), Point),
    };

    private static AutoRange Range(JsonObject a) => new(a["range"].Num("min"), a["range"].Num("max"), a["range"].Word("unit"), a["range"].Flag("log"), a["range"].Whole("decimals"));

    private static List<AutoPoint> Points(JsonObject a, string name) => a.Items(name, p => new AutoPoint(p.Num("bar"), p.Num("value"), p.Word("shape")));

    private static JsonObject Point(AutoPoint p) => new() { ["bar"] = p.Bar, ["value"] = p.Value, ["shape"] = p.Shape.Length > 0 ? p.Shape : null };
}
