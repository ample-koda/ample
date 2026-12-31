using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The knobs of a take as curves in a song, twin of web/lib/knob-take-writer.mjs.</summary>
public sealed class KnobTakeWriterTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "knob-take-writer";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["lanes"] = a => TwinVectors.List(
            KnobTakeWriter.Lanes(Turns(a), Beat, a.Num("first"), a.Num("last", 1e9), a.Num("loopFrom"), a.Num("loopTo")),
            l => new JsonObject
            {
                ["name"] = l.Parameter,
                ["points"] = TwinVectors.List(l.Points, p => new JsonObject { ["beat"] = p.Beat, ["value"] = p.Value, ["lap"] = p.Lap }),
            }),
        ["written"] = Written,
    };

    // a turn at `at` is heard at beat at / 250, growing over the laps
    private static double Beat(long at) => at / 250.0;

    private static List<KnobTurn> Turns(JsonObject a) =>
        a.Items("turns", t => new KnobTurn("pad", t["name"] is { } name ? name.GetValue<string>() : "cutoff", (long)t.Num("at"), t.Num("value"), string.Empty)
        {
            From = t["from"]?.GetValue<double>(),
        });

    private static JsonObject Written(JsonObject a)
    {
        string? had = a.Text("had");
        string text = $"composition \"t\" {{ ample 4  tempo 120  master-seed 1 }}\n\nsynth pad {{\n{(had is null ? string.Empty : $"  cutoff {had}\n")}}}\n";
        List<WrittenCurve> before = a["before"] is { } b ? [new WrittenCurve("pad", "cutoff", b["before"]?.GetValue<string>(), b.Word("written"))] : [];
        SongEditContext context = new(TwinSong.Spec, t => Parser.Parse(t, TwinSong.Spec), () => new ParseOptions());
        KnobsWritten made = KnobTakeWriter.Into(text, context, KnobTakeWriter.Lanes(Turns(a), Beat, 0, 1e9), before);
        return new JsonObject
        {
            ["value"] = Parser.Parse(made.Text, TwinSong.Spec).Blocks[0].Parameters.LastOrDefault(p => p.Name == "cutoff")?.Value,
            ["kept"] = TwinVectors.List(made.Kept, k => JsonValue.Create(k)),
            ["remarks"] = TwinVectors.List(made.Remarks, r => JsonValue.Create(r)),
        };
    }
}
