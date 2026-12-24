using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>Auto format of the board, twin of web/lib/auto-arrange.mjs.</summary>
public sealed class AutoArrangeTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "auto-arrange";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["arrange"] = a => Arrange(a),
    };

    private static JsonObject Arrange(JsonObject a)
    {
        ArrangeMode mode = a.Text("mode") switch { "ttb" => ArrangeMode.TopToBottom, "wrap" => ArrangeMode.Wrap, _ => ArrangeMode.LeftToRight };
        Dictionary<string, (double X, double Y)> placed = AutoArrange.Arrange(
            a.Items("nodes", n => new ArrangeNode(n.Word("id"), n.Num("x"), n.Num("y"), n.Num("w"), n.Num("h"), n.Flag("last"))),
            a.Items("links", l => (l.Word("from"), l.Word("to"))), a.Words("selected"), a.Words("pinned"), mode);
        return new JsonObject(placed.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)new JsonObject { ["x"] = p.Value.X, ["y"] = p.Value.Y })));
    }
}
