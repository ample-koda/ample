using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The generators of the piano roll, twin of web/lib/chords.mjs, roll-tools.mjs and riff.mjs (ticks there, beats here).</summary>
public sealed class RollToolsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "roll-tools";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["chords"] = _ => TwinVectors.List(RollTools.Chords, c => new JsonObject
        {
            ["id"] = c.Id,
            ["name"] = c.Name,
            ["category"] = c.Category,
            ["intervals"] = TwinVectors.List(c.Intervals, i => i),
        }),
        ["chordPitches"] = a => RollTools.ChordPitches(a.Whole("root"), a.Word("chord"), new ChordVoicing(
            a.Whole("inversion"), a.Flag("spread"), a.Flag("drop2"), a.Flag("octaveDouble"), a["bassNote"] is null ? null : a.Whole("bassNote"))) is { } pitches
            ? TwinVectors.List(pitches, p => p) : null,
        ["arpeggiate"] = a => Notes(RollTools.Arpeggiate(
            a.Items("notes", n => new ToolNote(n.Num("at") / Ticks, n.Num("length") / Ticks, n.Whole("pitch"), n.Whole("velocity"))),
            a.Text("mode") ?? "up", a.Num("rateTicks") / Ticks, a.Whole("gatePercent", 80), a.Whole("octaves", 1), a.Whole("seed", 1))),
        ["riff"] = a => Notes(RollTools.Riff(
            a.Num("at") / Ticks, a.Num("barTicks") / Ticks, a.Whole("bars", 1), a.Whole("density", 60), a.Whole("accentEvery", 4), a.Whole("root", 60),
            a.Whole("spread", 7), a.Whole("gatePercent", 80), a.Whole("seed", 1))),
    };

    private const double Ticks = 960;   // of a beat, as the vectors keep them

    // a length in whole ticks, as the web writes it
    private static JsonArray Notes(IEnumerable<ToolNote> notes) => TwinVectors.List(notes, n => new JsonObject
    {
        ["at"] = Math.Round(n.Start * Ticks, 6),
        ["length"] = Math.Max(1, Math.Floor((n.Length * Ticks) + 0.5)),
        ["pitch"] = n.Pitch,
        ["velocity"] = n.Velocity,
    });
}
