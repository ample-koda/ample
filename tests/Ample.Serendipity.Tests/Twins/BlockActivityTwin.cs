using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The play lights, twin of web/lib/block-activity.mjs.</summary>
public sealed class BlockActivityTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "block-activity";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["fxKinds"] = _ => TwinVectors.List(BlockActivity.FxKinds, k => k),
        ["fxKind"] = a => TwinVectors.List(a.Words("types"), t => BlockActivity.FxKind(t)),
        ["takeTime"] = a => TwinVectors.Of(BlockActivity.TakeTime(a.Num("seconds"), a.Num("bar"), a.Num("tempo"), a.Num("firstBar", 1), Parts(a))),
        ["localBar"] = a => BlockActivity.LocalBar(Parts(a), a.Num("bar")),
        ["inParts"] = a => BlockActivity.InParts(Parts(a), a.Num("bar")),
        ["songBar"] = a => TwinVectors.Of(BlockActivity.SongBar(a.Num("time"), a.Num("tempo"), a.Num("firstBar", 1))),
        ["levelAt"] = a => Level(a),
        ["activity"] = a => Activity(a),
        ["noteReferences"] = a => TwinVectors.List(BlockActivity.NoteReferences(a.Items("nodes", Node)), r => new JsonObject
        {
            ["from"] = r.From,
            ["to"] = r.To,
            ["spans"] = TwinVectors.List(r.Spans, s => new JsonArray(TwinVectors.Of(s.From), TwinVectors.Of(s.To))),
        }),
    };

    private static List<(int At, int Length)> Parts(JsonNode n) => n.Items("parts", p => (p.Whole("at"), p.Whole("length")));

    private static ActivityNode Node(JsonNode n) =>
        new(n.Word("id"), n.Word("tpl"), Parts(n), n.Flag("disabled"), n.Word("notes"), n["bars"] is null ? null : n.Num("bars"));

    private static JsonNode? Level(JsonObject a)
    {
        List<double> peaks = a.Items("peaks", p => p.GetValue<double>());
        float[] low = [.. peaks.Where((_, i) => i % 2 == 0).Select(p => (float)p)], high = [.. peaks.Where((_, i) => i % 2 == 1).Select(p => (float)p)];
        double? level = BlockActivity.LevelAt(
            new WavePeaks(low, high, a.Num("seconds")), a.Num("bar"), a.Num("tempo"), a.Num("firstBar", 1), a.Num("hold", 0.5), Parts(a));
        return level is { } l ? TwinVectors.Of(l) : null;
    }

    private static JsonObject Activity(JsonObject a)
    {
        ActivityState lit = BlockActivity.Activity(
            new ActivityGraph(
                a.Items("nodes", Node),
                a.Items("links", l => new ActivityLink(l.Word("from"), l.Word("out"), l.Word("to"), l.Word("inp"), l.Word("type"), l.Flag("disabled")))),
            a.Num("bar"));
        return new()
        {
            ["nodes"] = TwinVectors.List(lit.Nodes.Order(StringComparer.Ordinal), n => n),
            ["links"] = TwinVectors.List(lit.Links.Order(StringComparer.Ordinal), l => l),
        };
    }
}
