using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The pattern of a chop block, twin of parsePattern in web/lib/clientside-chop.mjs.</summary>
public sealed class ChopTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "chop";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["cuts"] = a => TwinVectors.List(ChopSteps.Cuts(a.Text("text")) ?? [0], c => WebRounding.HalfUp(c * 1000)),
        ["parsePattern"] = a => ChopSteps.Parse(a.Text("text"), a.Whole("slices")) is var (steps, error) && error is null
            ? new JsonObject { ["steps"] = TwinVectors.List(steps, s => new JsonObject { ["slice"] = s.Slice, ["times"] = s.Times }) }
            : new JsonObject { ["error"] = error },
    };
}
