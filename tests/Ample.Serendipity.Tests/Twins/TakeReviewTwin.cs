using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The review of a long take, twin of web/lib/virtual-keys.mjs and take-range.mjs.</summary>
public sealed class TakeReviewTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "take-review";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["bars"] = a => TakeReview.Bars(Notes(a), a.Num("beatsPerBar")),
        ["select"] = a => TakeReview.Select(Notes(a), a.Whole("from"), a.Whole("to"), a.Num("beatsPerBar")) is var (notes, bars)
            ? new JsonObject
            {
                ["bars"] = bars,
                ["notes"] = TwinVectors.List(notes, n => new JsonObject { ["at"] = n.Start, ["length"] = n.Length, ["pitch"] = n.Pitch }),
            }
            : null,
        ["barAt"] = a => TakeReview.BarAt(a.Num("x"), a.Num("width"), a.Whole("bars")),
        ["editRange"] = a => TakeReview.EditRange(a.Word("which") == "from", a.Text("text"), (a["current"].Whole("from"), a["current"].Whole("to")), a.Whole("bars")) is var (from, to)
            ? new JsonObject { ["from"] = from, ["to"] = to }
            : null,
    };

    private static List<ToolNote> Notes(JsonObject a) => a.Items("notes", n => new ToolNote(n.Num("at"), n.Num("length"), n.Whole("pitch"), 100));
}
