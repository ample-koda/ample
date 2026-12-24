using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The markdown of a tooltip, twin of markdownBlocks in web/lib/doc-comments.mjs.</summary>
public sealed class DocBlocksTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "doc-blocks";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["blocks"] = a => TwinVectors.List(DocTip.Blocks(a.Word("markdown")), Block),
    };

    private static JsonObject Block(DocBlock b) => b.Kind switch
    {
        "code" => new() { ["type"] = "code", ["text"] = b.Text },
        "list" => new() { ["type"] = "list", ["items"] = TwinVectors.List(b.Items, item => TwinVectors.List(item, Part)) },
        _ => new() { ["type"] = "p", ["parts"] = TwinVectors.List(b.Parts, Part) },
    };

    // the web leaves out a mark that is not set
    private static JsonObject Part(DocPart p) => new() { ["text"] = p.Text, ["code"] = p.Code ? true : null, ["bold"] = p.Bold ? true : null };
}
