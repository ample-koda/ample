using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The automation editor, twin of web/lib/automation-model.mjs.</summary>
public sealed class AutomationTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "automation";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["range"] = a => Range(AutomationModel.RangeOf(a.Word("type"), a.Word("name"), a.Fields("params"))),
        ["isAutomation"] = a => AutomationModel.IsAutomation(a.Text("text")),
        ["unreadable"] = a => AutomationModel.Unreadable(a.Text("text"), a.Whole("decimals")),
        ["parse"] = a => AutomationModel.Parse(a.Text("text"), a.Whole("decimals")) is { } points ? TwinVectors.List(points, Point) : null,
        ["format"] = a => AutomationModel.Format(Points(a)),
        ["startingPoints"] = a => TwinVectors.List(AutomationModel.StartingPoints(a.Text("text"), a.Num("fallback"), a.Whole("bars")), Point),
        ["valueAt"] = a => AutomationModel.ValueAt(Points(a), a.Num("bar"), a.Flag("log")) is { } v ? TwinVectors.Of(v) : null,
        ["drawnPath"] = a => TwinVectors.List(AutomationModel.DrawnPath(Points(a)), p => new JsonObject { ["bar"] = p.Bar, ["value"] = p.Value }),
        ["previewWindow"] = a => AutomationModel.PreviewWindow(a.Num("center"), a.Whole("total"), a.Whole("size", 8)) is var (first, bars)
            ? new JsonObject { ["firstBar"] = first, ["bars"] = bars } : null,
    };

    private static List<AutoPoint> Points(JsonObject a) => a.Items("points", p => new AutoPoint(p.Num("bar"), p.Num("value"), p.Word("shape")));

    private static JsonObject Point(AutoPoint p) => new() { ["bar"] = p.Bar, ["value"] = p.Value, ["shape"] = p.Shape.Length > 0 ? p.Shape : null };

    private static JsonObject? Range(AutoRange? r) => r is null ? null : new() { ["min"] = r.Min, ["max"] = r.Max, ["unit"] = r.Unit, ["log"] = r.Log };
}
