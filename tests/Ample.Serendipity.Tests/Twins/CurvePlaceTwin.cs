using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The value of a curve at a place, twin of web/lib/curve-place.mjs.</summary>
public sealed class CurvePlaceTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "curve-place";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["valueAt"] = a => CurvePlace.ValueAt(a.Text("text"), a.Num("bar"), a.Num("barSeconds", 2)) is { } value ? TwinVectors.Of(value) : null,
    };
}
