using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The words for draft, live and bare metal, twin of web/lib/koda-text.mjs.</summary>
public sealed class KodaRiskTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "koda-risk";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["label"] = a => KodaRisk.Label(a.Text("risk")),
        ["mode"] = a => KodaRisk.ModeLine(a.Text("risk")),
    };
}
