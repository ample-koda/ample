using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What Koda looks at, in words, and an answer in its parts (web: <c>koda-context.mjs</c>).</summary>
public sealed class KodaLooksTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "koda-looks";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["name"] = a => KodaItems.Name(a.Items("items", Item)),
        ["says"] = a => KodaItems.Describe(a.Items("items", Item)),
        ["answer"] = a => KodaAnswer.Of(a.Word("text")) is var parts ? new JsonObject { ["title"] = parts.Title, ["text"] = parts.Text, ["more"] = parts.More } : null,
    };

    private static KodaItem Item(JsonNode a) => a.Word("kind") switch
    {
        "block" => KodaItems.Block(a.Word("block"), a.Word("type")),
        "group" => KodaItems.Group(a.Word("id"), a.Word("title"), a.Items("members", m => (m.Word("block"), m.Word("type")))),
        "part" => KodaItems.Part(a.Word("area"), a.Word("label"), a.Word("hint"), a.Word("value"), a.Word("context"), a.Word("block")),
        "field" => KodaItems.Field(a.Word("block"), a.Word("type"), a.Word("param"), a.Word("value")),
        "type" => KodaItems.Type(a.Word("type"), a.Word("title")),
        "template" => KodaItems.Template(a.Word("name"), a.Word("say"), a.Flag("project")),
        "port" => KodaItems.Port(a.Word("block"), a.Word("dir") == "out", a.Word("name"), a.Word("type")),
        "file" => KodaItems.File(a.Word("path"), a.Flag("folder")),
        "tab" => KodaItems.Tab(a.Word("path")),
        "bar" => KodaItems.Bar(a.Word("block"), a.Num("at"), a.Num("length"), a.Word("name")),
        "song" => KodaItems.Song(a.Word("name"), a.Word("path")),
        "arrangement" => KodaItems.Arrangement(a.Whole("bar")),
        "code" => KodaItems.Code("song.amplet", a.Word("all"), a.Whole("from"), a.Whole("to")),
        var kind => throw new InvalidOperationException("no item of the kind " + kind),
    };
}
