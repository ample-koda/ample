using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The numbers and curves of a component's controls, twin of web/lib/component-values.mjs.</summary>
public sealed class ComponentValuesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "component-values";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["usesLayout"] = a => ComponentLayout.UsesLayout(a.Items("nodes", Node)),
        ["propertiesIn"] = a => TwinVectors.List(ComponentLayout.PropertiesIn(a.Items("nodes", Node)).Order(StringComparer.Ordinal), n => n),
        ["range"] = a => Range(ComponentLayout.RangeOf(Property(a["property"]!))),
        ["numberText"] = a => ComponentLayout.NumberText(a.Num("value"), a.Text("unit")),
        ["curve"] = a => TwinVectors.List(ComponentLayout.CurvePoints(a.Text("text")), p => new JsonObject { ["x"] = p.X, ["y"] = p.Y }),
        ["curveText"] = a => ComponentLayout.CurveText(ComponentLayout.CurvePoints(a.Text("text"))),
    };

    private static ComponentUiNode Node(JsonNode n) =>
        new(n.Word("kind"), n.Text("property"), n.Text("second"), null, null, n.Items("children", Node), 0, 0, 0);

    private static ComponentProperty Property(JsonNode p)
    {
        List<ComponentAnnotation> marks = [];
        foreach ((string name, string key) in new[] { ("MinValue", "min"), ("MaxValue", "max"), ("Step", "step") })
        {
            if (p[key] is { } value) marks.Add(new ComponentAnnotation(name, [value.ToJsonString()], 0, 0));
        }

        return new ComponentProperty("p", p.Word("type"), null, null, 0, marks, null);
    }

    private static JsonObject Range((double Min, double Max, double Step, int Decimals, bool Log) r) => new()
    {
        ["min"] = r.Min,
        ["max"] = r.Max,
        ["step"] = r.Step,
        ["decimals"] = r.Decimals,
        ["scale"] = r.Log ? "log" : "lin",
    };
}
