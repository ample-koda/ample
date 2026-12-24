using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The notes text and the chord actions of the piano roll, twin of web/lib/notes-model.mjs.</summary>
public sealed class NotesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "notes";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["entry"] = a => NotesText.Parse(a.Word("entry")).Notes is [var note] ? NotesText.Entry(note) : null,
        ["parse"] = a => NotesText.Parse(a.Word("text")) is var (notes, unread)
            ? new JsonObject { ["notes"] = TwinVectors.List(notes, n => NotesText.Entry(n)), ["unread"] = TwinVectors.List(unread, u => u) }
            : null,
        ["chord"] = a => TwinVectors.List(NotesText.ChordOf(NotesText.Parse(a.Word("text")).Notes, Chosen(a)).Order(), i => i),
        ["voiced"] = a => TwinVectors.List(NotesText.Voiced(NotesText.Parse(a.Word("text")).Notes, Chosen(a), a.Word("action"), a.Num("beatsPerBar")), p => p),
    };

    private static List<int> Chosen(JsonObject a) => a.Items("chosen", n => n.GetValue<int>());
}
