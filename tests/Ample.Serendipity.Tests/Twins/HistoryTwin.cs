using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The lines of the history, twin of web/app/history-model.js.</summary>
public sealed class HistoryTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "history";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["lineOf"] = a => TwinVectors.Map(LineOf(new HistoryModel(History(a))), l => l),
        ["parent"] = a => new HistoryModel(History(a)).Parent(a.Word("name")),
        ["branches"] = a => TwinVectors.List(OutlineModel.Branches(History(a)), r => new JsonObject { ["name"] = r.Name, ["depth"] = r.Depth }),
        ["shortId"] = a => OutlineModel.ShortId(a.Text("id")),
    };

    // every revision a line reaches, also the head of a line whose revision is not in the list
    private static Dictionary<string, string> LineOf(HistoryModel model) =>
        model.History.Nodes.Select(n => n.NodeId).Concat(model.History.Lines.Select(l => l.Head)).Distinct(StringComparer.Ordinal)
            .Where(id => model.LineOf(id) is not null).ToDictionary(id => id, id => model.LineOf(id)!, StringComparer.Ordinal);

    private static OutlineHistory History(JsonObject a)
    {
        JsonNode? h = a["history"];
        return new(
            h.Word("current"),
            h.Items("lines", l => new OutlineLine(l.Word("name"), l.Word("head"), l.Flag("archived"))),
            [],
            h.Items("nodes", n => new OutlineNode(n.Word("nodeId"), n.Text("parentId"), n.Word("message"))));
    }
}
