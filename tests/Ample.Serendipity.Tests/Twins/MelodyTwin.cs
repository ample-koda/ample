using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The melody and chords editor, twin of web/lib/melody-model.mjs.</summary>
public sealed class MelodyTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "melody";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["midiOf"] = a => MelodyText.MidiOf(a.Word("name")),
        ["nameOf"] = a => MelodyText.NameOf(a.Whole("midi")),
        ["number"] = a => MelodyText.Short(a.Num("n")),
        ["parseMelody"] = a => Read(a["ample"] is null ? MelodyText.ParseMelody(a.Text("text")) : MelodyText.ParseMelody(a.Text("text"), a.Whole("ample"))),
        ["effectiveVelocity"] = a => MelodyText.EffectiveVelocity(Note(a["note"]!), Marks(a)),
        ["writeMelody"] = a => MelodyText.Melody(a.Items("notes", Note), Marks(a), a.Num("trailingRest")),
        ["overlaps"] = a => a.Items("notes", Note) is var n && MelodyText.Overlaps(n, a.Num("at"), a.Num("len"), Except(n, a)),
        ["room"] = a => a.Items("notes", Note) is var n ? TwinVectors.Of(MelodyText.Room(n, a.Num("at"), a.Num("limit"), Except(n, a))) : null,
        ["qualityChoices"] = _ => TwinVectors.List(MelodyText.QualityChoices, q => new JsonArray(q.Suffix, q.Label)),
        ["parseChords"] = a => TwinVectors.List(MelodyText.ParseChords(a.Text("text")), bar => TwinVectors.List(bar, Chord)),
        ["rewriteChords"] = a => MelodyText.Chords(MelodyText.ParseChords(a.Text("text"))),
        ["chordClasses"] = a => TwinVectors.List(MelodyText.ChordClasses(MelodyText.ParseChord(a.Word("chord"))), c => c),
        ["roman"] = a => MelodyText.Roman(MelodyText.ParseChord(a.Word("chord")), a.Whole("key"), a.Flag("minor")),
    };

    private static MelodyNote Note(JsonNode n) => new(n.Whole("midi"), n.Num("at"), n.Num("len"), n["vel"] is null ? null : n.Whole("vel"));

    private static List<MelodyMark> Marks(JsonObject a) => a.Items("marks", m => new MelodyMark(m.Num("at"), m.Word("text")));

    private static MelodyNote? Except(List<MelodyNote> notes, JsonObject a) => a["except"] is null ? null : notes[a.Whole("except")];

    private static JsonObject Chord(ChordWord c) =>
        c.Raw is not null ? new() { ["raw"] = c.Raw } : new() { ["root"] = c.Root, ["quality"] = c.Quality, ["bass"] = c.Bass };

    // a text that is not understood is left alone by both editors, so only that and its first reason are compared
    private static JsonObject Read(Melody m) => !m.Ok ? new() { ["problem"] = m.Problem } : new()
    {
        ["notes"] = TwinVectors.List(m.Notes, n => new JsonObject { ["midi"] = n.Midi, ["at"] = n.At, ["len"] = n.Length, ["vel"] = n.Velocity }),
        ["marks"] = TwinVectors.List(m.Marks, k => new JsonObject { ["at"] = k.At, ["text"] = k.Text }),
        ["total"] = m.Total,
        ["trailingRest"] = m.TrailingRest,
    };
}
