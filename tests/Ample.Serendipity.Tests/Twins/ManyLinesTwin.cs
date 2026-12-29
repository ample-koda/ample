using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The views of a song with many lines, twin of web/lib/many-lines.mjs.</summary>
public sealed class ManyLinesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "many-lines";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["folds"] = a => ManyLines.Folds(a.Word("choice"), a.Whole("count"), a.Whole("from")),
        ["parts"] = a => TwinVectors.List(ManyLines.Parts(a.Items("lines", l => new ManyLine(l.Text("group"), l.Whole("number")))), p => new JsonObject
        {
            ["title"] = p.Title,
            ["block"] = p.Block,
            ["lines"] = TwinVectors.List(p.Lines, i => i),
        }),
        ["shows"] = a => ManyLines.Shows(a.Flag("folds"), a.Flag("open"), a.Flag("kept"), a["only"]?.GetValue<bool>()),
        ["matches"] = a => ManyLines.Matches(a.Word("search"), a.Words("names")),
        ["sounds"] = a => ManyLines.Sounds(a.Items("clips", Clip), a.Num("bar")),
        ["small"] = a => TwinVectors.List(ManyLines.Small(a.Items("lines", l => (IReadOnlyList<(double, double)>)[.. l.AsArray().Select(c => Clip(c!))]), a.Whole("bands", ManyLines.Bands)), c => new JsonObject
        {
            ["band"] = c.Band,
            ["start"] = c.Start,
            ["length"] = c.Length,
        }),
        ["open"] = a =>
        {
            FoldState state = new() { Folds = a.Flag("folds") };
            state.SetAll(a.Words("opened"), true);
            state.SetAll(a.Words("closed"), false);
            if (a["then"] is { } then) state.Folds = then.GetValue<bool>();
            return state.IsOpen(a.Word("ask"));
        },
    };

    private static (double Start, double Length) Clip(JsonNode clip) => (clip.Num("start"), clip.Num("length"));
}
