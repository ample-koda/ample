using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>Small texts that both Studios show, twin of web/lib/display-text.mjs.</summary>
public sealed class DisplayTextTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "display-text";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["size"] = a => TxOverview.Size((long)a.Num("bytes")),
        ["clock"] = a => FilePreviewWindow.Clock(a.Num("seconds")),
        ["matches"] = a => OutlinePanel.Matches(Row(a!["row"]), a.Text("query")),
    };

    private static OutlineBlock Row(JsonNode? r) => new(r.Word("name"), r.Word("title"), r.Word("type"), r.Word("class"), false, 1);
}
