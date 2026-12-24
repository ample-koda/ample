using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The beat wizard, twin of web/lib/beat-model.mjs.</summary>
public sealed class BeatsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "beats";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["parseGrid"] = a => Voices(BeatModel.ParseGrid(a.Text("text"))),
        ["fillGridOf"] = a => Voices(BeatModel.FillGridOf(a.Text("text"))),
        ["mapVoices"] = a => TwinVectors.Map(BeatModel.MapVoices(a.Words("beat"), a.Words("kit")), v => v),
        ["gridOnKit"] = a => BeatModel.GridOnKit(BeatModel.ParseGrid(a.Text("text")), Mapping(a)) is var (grid, skipped)
            ? new JsonObject { ["grid"] = grid, ["skipped"] = TwinVectors.List(skipped, s => s) } : null,
        ["tempoFit"] = a => BeatModel.TempoFit(a.Num("bpm"), a.Num("min"), a.Num("max")) is var (kind, text) ? new JsonObject { ["kind"] = kind, ["text"] = text } : null,
        ["blockNameOf"] = a => BeatModel.BlockNameOf(a.Text("id")),
    };

    private static JsonArray Voices(IReadOnlyList<BeatVoice> voices) =>
        TwinVectors.List(voices, v => new JsonObject { ["voice"] = v.Voice, ["steps"] = v.Steps, ["mods"] = TwinVectors.List(v.Mods, m => m) });

    private static Dictionary<string, string?> Mapping(JsonObject a) =>
        a["mapping"]!.AsObject().ToDictionary(p => p.Key, p => p.Value?.GetValue<string>(), StringComparer.Ordinal);
}
