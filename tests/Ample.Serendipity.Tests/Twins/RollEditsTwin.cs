using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The note edits of the piano roll that are not a drag (web: <c>lite-gestures.mjs</c>, <c>lite-roll-model.mjs</c>, <c>notes-model.mjs</c>).</summary>
public sealed class RollEditsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "roll-edits";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["paste"] = a => Nodes(RollEdits.Place(RollEdits.Copy(Notes(a)), a.Num("at"), a.Num("beatsPerBar"))),
        ["duplicate"] = a => Nodes(RollEdits.Place(RollEdits.Copy(Notes(a)), RollEdits.DuplicateAt(Notes(a))!.Value, a.Num("beatsPerBar"))),
        ["repeatAt"] = a => RollEdits.RepeatAt(a.Items("notes", Span), a.Items("others", Span), a.Num("grid"), a.Num("beatsPerBar"))!.Value,
        ["quantize"] = a => Nodes(RollEdits.WithoutDoubles(Notes(a).Select(n => RollEdits.Quantize(n, a.Num("grid"), 1, a.Num("beatsPerBar"))))),
        ["split"] = a => RollEdits.Split(Item(a["note"]!), a.Num("at")) is { } parts ? Nodes([parts.First, parts.Second]) : null,
        ["ramp"] = a =>
        {
            (double Beat, int Velocity) from = End(a["from"]!), to = End(a["to"]!);
            Dictionary<int, int> ramp = RollEdits.Ramp(a.Items("starts", TwinVectors.Number), from.Beat, from.Velocity, to.Beat, to.Velocity);
            return new JsonObject(ramp.Select(r => KeyValuePair.Create(r.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), (JsonNode?)r.Value)));
        },
    };

    private static List<RollItem> Notes(JsonObject a) => a.Items("notes", Item);

    private static RollItem Item(JsonNode n) => new(TwinVectors.Number(n[0]!), TwinVectors.Number(n[1]!), n[2]!.GetValue<int>(), n[3]!.GetValue<int>());

    private static RollItem Span(JsonNode n) => new(TwinVectors.Number(n[0]!), TwinVectors.Number(n[1]!), 60, 96);

    private static (double Beat, int Velocity) End(JsonNode n) => (TwinVectors.Number(n[0]!), n[1]!.GetValue<int>());

    private static JsonArray Nodes(IEnumerable<RollItem> notes) =>
        TwinVectors.List(notes, n => new JsonArray(n.Start, n.Length, n.Pitch, n.Velocity));
}
