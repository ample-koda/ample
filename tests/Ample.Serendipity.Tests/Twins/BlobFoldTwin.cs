using System.Text.Json.Nodes;
using ICSharpCode.AvalonEdit.Document;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The closed fold of the bytes a song carries, twin of web/lib/blob-fold.mjs.</summary>
public sealed class BlobFoldTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "blob-fold";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["folds"] = a =>
        {
            TextDocument document = new(a.Word("text"));
            return TwinVectors.List(document.Lines.Select(l => (Line: l, Found: CodeEditor.BlobFold(document, l))).Where(f => f.Found is not null), f => new JsonObject
            {
                ["line"] = f.Line.LineNumber - 1,
                ["text"] = f.Found!.Value.Fold.Name.Trim('{', '}', ' '),
            });
        },
    };
}
