using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The level rules of a mixer strip, twin of web/lib/mixer-level.mjs.</summary>
public sealed class MixerLevelTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "mixer-level";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["read"] = a => MixerLevels.Read(a.Text("text")),
        ["typed"] = a => MixerLevels.Typed(a.Text("text")),
        ["faderAt"] = a => MixerLevels.FaderAt(a.Num("db")),
        ["aboveScale"] = a => MixerLevels.AboveScale(a.Num("db")),
        ["step"] = a => MixerLevels.Step(a.Num("db"), a.Num("by")),
    };
}
