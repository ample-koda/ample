using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The values that keep their decimals, twin of the table in web/lib/studio-math.js.</summary>
public sealed class FineValuesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "fine-values";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["fine"] = a => Fine.Is(a.Word("type"), a.Word("name")),
    };
}
