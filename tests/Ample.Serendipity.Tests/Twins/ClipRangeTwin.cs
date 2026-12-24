using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The part of a sound and the view in the clipper, twin of web/lib/clip-range.mjs.</summary>
public sealed class ClipRangeTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "clip-range";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["seconds"] = a => TwinVectors.Of(ClipRegion.Seconds(a.Text("text"))),
        ["region"] = a => Region(a),
    };

    private static JsonObject Region(JsonNode? a)
    {
        ClipRegion r = new(a.Num("total"), a.Text("from"), a.Text("to"));
        foreach (JsonArray step in a.Items("steps", s => s.AsArray()))
        {
            double At(int i) => TwinVectors.Number(step[i]!);
            switch (step[0]!.GetValue<string>())
            {
                case "start": r.SetStart(At(1)); break;
                case "end": r.SetEnd(At(1)); break;
                case "span": r.Span(At(1), At(2)); break;
                case "zoom": r.Zoom(At(1), At(2)); break;
                case "pan": r.Pan(At(1)); break;
                default: r.ZoomToPart(); break;
            }
        }

        return new JsonObject
        {
            ["total"] = r.Total,
            ["start"] = r.Start,
            ["end"] = r.End,
            ["viewStart"] = r.ViewStart,
            ["viewEnd"] = r.ViewEnd,
            ["whole"] = r.Whole,
        };
    }
}
