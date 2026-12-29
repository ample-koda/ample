using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The note tools of the piano roll, twin of web/lib/chop.mjs, strum.mjs and roll-tools.mjs (ticks there, beats here).</summary>
public sealed class RollNoteToolsTwin : TwinAdapter
{
    private const double Ticks = 960;   // of a beat, as the vectors keep them

    /// <inheritdoc/>
    public override string Topic => "roll-note-tools";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["chop"] = a => Notes(RollTools.Chop([Pick(a["note"]!)], new ChopOptions(a.Word("division"), a.Whole("gatePercent", 100), a.Text("ramp") ?? "flat", a.Whole("seed", 1)))),
        ["strum"] = a => Notes(RollTools.Strum(
            a.Items("notes", n => Pick(n)),
            new StrumOptions(a.Text("direction") ?? "down", a.Text("curve") ?? "even", a.Num("totalTicks") / Ticks, a.Whole("accentPercent", 20), a["keepEnds"] is null || a.Flag("keepEnds")))),
        ["legato"] = a => Notes(RollTools.Legato(a.Items("notes", n => Pick(n)), 1000)),
    };

    private static RollPick Pick(JsonNode n) => new(new RollItem(n.Num("at") / Ticks, n.Num("length") / Ticks, n.Whole("pitch"), n.Whole("velocity")), false);

    // in whole ticks, as the web writes them
    private static JsonArray Notes(IEnumerable<RollPick> picks) => TwinVectors.List(picks.Select(p => p.Note).OrderBy(n => n.Start).ThenBy(n => n.Pitch), n => new JsonObject
    {
        ["at"] = Math.Floor((n.Start * Ticks) + 0.5),
        ["length"] = Math.Floor((n.Length * Ticks) + 0.5),
        ["pitch"] = n.Pitch,
        ["velocity"] = n.Velocity,
    });
}
