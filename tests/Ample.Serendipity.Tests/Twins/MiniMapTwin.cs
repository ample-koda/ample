using System.Text.Json.Nodes;
using System.Windows;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The minimap of the board, twin of web/lib/mini-map.mjs.</summary>
public sealed class MiniMapTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "mini-map";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["fit"] = a => MiniMap.Fit(a.Items("cards", c => new Rect(c.Num("x"), c.Num("y"), c.Num("width"), c.Num("height"))), a.Num("width"), a.Num("height")) is { } f
            ? new JsonObject { ["x0"] = f.X0, ["y0"] = f.Y0, ["s"] = f.Scale }
            : null,
        ["visible"] = a => MiniMap.Visible(a!["view"].Num("x"), a["view"].Num("y"), a["view"].Num("k"), a.Num("width"), a.Num("height")) is var r
            ? new JsonObject { ["x"] = TwinVectors.Of(r.X), ["y"] = TwinVectors.Of(r.Y), ["width"] = r.Width, ["height"] = r.Height }
            : null,
        ["centred"] = a => MiniMap.CentreOn(new Point(a.Num("x"), a.Num("y")), a.Num("zoom"), a.Num("width"), a.Num("height")) is var (x, y)
            ? new JsonObject { ["x"] = TwinVectors.Of(x), ["y"] = TwinVectors.Of(y) }
            : null,
    };
}
