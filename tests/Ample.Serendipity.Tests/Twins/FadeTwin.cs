using System.Text.Json.Nodes;
using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The fade editor, twin of web/lib/fade-model.mjs.</summary>
public sealed class FadeTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "fade";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["shapes"] = _ => TwinVectors.List(FadeModel.Shapes, s => s.Id),
        ["fadeable"] = a => FadeModel.FadeableParameter(a.Word("type")) == a.Word("name"),
        ["parse"] = a => FadeModel.Parse(a.Text("text")) is { } f
            ? new JsonObject { ["fadeIn"] = f.In, ["start"] = Position(f.Start), ["length"] = Position(f.Length), ["shape"] = FadeModel.ShapeId(f.Shape) }
            : null,
        ["rewrite"] = a => FadeModel.Parse(a.Text("text")) is { } f ? FadeModel.Format(f) : null,
        ["amountAt"] = a => TwinVectors.Of(FadeModel.AmountAt(FadeModel.Parse(a.Text("text"))!, a.Num("seconds"), a.Num("secondsPerBar"))),
    };

    private static JsonObject Position(FadePosition p) => new() { ["value"] = p.Micro / 1e6, ["seconds"] = p.Seconds };
}
