using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The colours of a block, twin of web/lib/tint.mjs and the hue of web/lib/wave-shape.mjs.</summary>
public sealed class CardLooksTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "card-looks";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["tints"] = _ => new JsonObject(BlockTints.All.Select(t =>
            KeyValuePair.Create<string, JsonNode?>(t.Name, $"#{t.Colour.R:x2}{t.Colour.G:x2}{t.Colour.B:x2}"))),
        ["tintOf"] = a => BlockTints.NameOf(a.Text("tint")),
        ["hue"] = a => WaveColors.Hue(a.Word("block")),
    };
}
