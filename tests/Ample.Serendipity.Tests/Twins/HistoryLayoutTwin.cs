using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The drawings and texts of the history views, twin of web/app/history-layout.js.</summary>
public sealed class HistoryLayoutTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "history-layout";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["tree"] = a => Tree(BranchTree.Of(
            Model(a), a.Text("chosen"), a.Items("folded", n => n.GetValue<string>()).ToHashSet(StringComparer.Ordinal), a.Flag("withDropped"), a.Text("query"))),
        ["foldable"] = a => Words(BranchTree.Foldable(Model(a), a.Flag("withDropped"))),
        ["graph"] = a => Graph(HistoryGraph.Of(Model(a), a.Flag("advanced"), a.Flag("newestFirst"))),
        ["facts"] = a => TwinVectors.List(
            RevisionDetail.Facts(Model(a), Model(a).Node(a.Word("node"))!, a.Flag("advanced")), f => Words([f.Name, f.Value])),
        ["go"] = a => Go(RevisionDetail.Go(Model(a).GoTargets(a.Word("node")))),
    };

    private static JsonArray Words(IEnumerable<string> words) => TwinVectors.List(words, w => w);

    private static JsonObject Tree(BranchTree tree) => new()
    {
        ["width"] = tree.Width,
        ["height"] = tree.Height,
        ["boxes"] = TwinVectors.List(tree.Boxes, b => new JsonObject
        {
            ["name"] = b.Line.Name,
            ["parent"] = b.Parent,
            ["x"] = b.X,
            ["y"] = b.Y,
            ["tip"] = b.Tip?.NodeId,
            ["dots"] = Words(b.Dots.Select(n => n.NodeId)),
            ["hasChildren"] = b.HasChildren,
            ["folded"] = b.Folded,
            ["onPath"] = b.OnPath,
            ["match"] = b.Match,
            ["mergedInto"] = b.MergedInto,
        }),
    };

    private static JsonObject Graph(HistoryGraph graph) => new()
    {
        ["lanes"] = Words(graph.Lanes),
        ["slots"] = TwinVectors.List(graph.Slots, s => new JsonObject
        {
            ["node"] = s.Node.NodeId,
            ["branch"] = s.Branch,
            ["lane"] = s.Lane,
            ["parent"] = s.Parent,
            ["dashed"] = s.Dashed,
            ["merged"] = s.Merged,
            ["mergedDashed"] = s.MergedDashed ? true : null,
            ["here"] = s.Here,
            ["studio"] = s.Studio,
            ["dropped"] = s.Dropped,
            ["above"] = s.Above,
            ["labels"] = Words(s.Labels),
            ["name"] = s.Name,
            ["meta"] = s.Meta,
        }),
    };

    private static JsonObject Go((string Label, string Tip, bool Enabled) button) =>
        new() { ["label"] = button.Label, ["tip"] = button.Tip, ["enabled"] = button.Enabled };

    private static HistoryModel Model(JsonObject a)
    {
        JsonNode? h = a["history"];
        return new HistoryModel(new OutlineHistory(
            h.Word("current"),
            h.Items("lines", l => new OutlineLine(l.Word("name"), l.Word("head"), l.Flag("archived"))),
            h.Items("tags", t => new OutlineTag(t.Word("name"), t.Word("nodeId"), string.Empty)),
            h.Items("nodes", n => new OutlineNode(
                n.Word("nodeId"), n.Text("parentId"), n.Word("message"), n.Word("at"), n.Word("kind"), n.Whole("files"),
                n["redux"] is null ? null : n.Whole("redux"))
            {
                OtherId = n.Text("otherId"),
                Undone = n["undone"] is not null && n.Flag("undone"),
                HeldBy = n["heldBy"] is null ? null : [.. n.Items("heldBy", w => w.GetValue<string>())],
            })));
    }
}
