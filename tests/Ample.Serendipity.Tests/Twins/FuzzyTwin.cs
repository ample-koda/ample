using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The quick file switcher, twin of web/lib/fuzzy.mjs.</summary>
public sealed class FuzzyTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "fuzzy";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["score"] = a => TwinVectors.Of(FileSwitcher.Score(a.Word("query"), a.Word("path"))),
        ["rank"] = a => TwinVectors.List(FileSwitcher.Rank(a.Words("paths"), a.Text("query"), a.Words("recent"), a.Whole("limit", 30)), p => p),
    };
}
