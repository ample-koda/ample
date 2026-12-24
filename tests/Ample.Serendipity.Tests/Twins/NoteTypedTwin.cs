using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The typed completion inside a note step, twin of web/lib/note-typed.mjs.</summary>
public sealed class NoteTypedTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "note-typed";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["context"] = a => NoteTypedCompletion.Context(a.Word("before")) is { } c ? Context(c) : null,
        ["activeParam"] = a => NoteTypedCompletion.ActiveParam(NoteTypedCompletion.Context(a.Word("before")))?.Name,
        ["completion"] = a => NoteTypedCompletion.At(a.Word("before")) is var (word, items)
            ? new JsonObject { ["word"] = word, ["items"] = TwinVectors.List(items, i => new JsonObject { ["label"] = i.Label, ["detail"] = i.Detail }) } : null,
    };

    private static JsonObject Context(NoteCallContext c) => new()
    {
        ["call"] = c.Call,
        ["piped"] = c.Piped,
        ["index"] = c.Index,
        ["named"] = c.Named,
        ["valueText"] = c.ValueText,
        ["inString"] = c.InString,
        ["used"] = TwinVectors.List(c.Used.Order(StringComparer.Ordinal), u => u),
    };
}
