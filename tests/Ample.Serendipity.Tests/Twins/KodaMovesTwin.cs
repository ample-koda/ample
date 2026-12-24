using System.Text.Json.Nodes;
using System.Windows;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>Where Koda is, the lines it draws and the blocks a text names, twin of web/lib/koda-presence.mjs, koda-strand.mjs and koda-glance.mjs.</summary>
public sealed class KodaMovesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "koda-moves";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["presence"] = Presence,
        ["strand"] = Strand,
        ["end"] = a => TwinPoint(KodaStrand.NearestOnRect(new Rect(At(a["rect"]!, "left", "top"), At(a["rect"]!, "right", "bottom")), At(a["from"]!, "x", "y"))),
        ["named"] = a => TwinVectors.List(KodaStrand.NamedBlocks(a.Word("text"), a.Words("ids")), n => n),
    };

    private static Point At(JsonNode p, string x, string y) => new(p.Num(x), p.Num(y));

    private static JsonObject TwinPoint(Point p) => new() { ["x"] = p.X, ["y"] = p.Y };

    private static JsonArray Presence(JsonObject a)
    {
        KodaPresence s = KodaPresence.Initial(a["start"].Flag("hidden"), a["start"].Flag("muted"));
        return TwinVectors.List(a.Words("steps"), step =>
        {
            s = step switch
            {
                "hide" => s.Hide(),
                "hidden" => s.Hid(),
                "show" => s.Show(),
                "appeared" => s.Appeared(),
                "ready" => s.Ready(),
                "mute" => s with { Muted = true },
                "unmute" => s with { Muted = false },
                _ => throw new ArgumentException("Unknown step: " + step),
            };
            return new JsonObject
            {
                ["place"] = s.Place.ToString().ToLowerInvariant(),
                ["muted"] = s.Muted,
                ["pending"] = s.Pending,
                ["bubble"] = s.MayOpenBubble,
                ["atEdge"] = s.AtEdge,
            };
        });
    }

    // the web writes the control point into a path, on one decimal
    private static JsonObject Strand(JsonObject a)
    {
        Point from = At(a["a"]!, "x", "y"), b = At(a["b"]!, "x", "y"), to = a["moved"] is { } moved ? At(moved, "x", "y") : b;
        KodaStrand s = new(from, b);
        JsonArray seen = [];
        for (int i = 0; i < a.Whole("steps"); i++)
        {
            s.Step(from, to, a.Num("dt"), a.Num("slack", 0.2));
            seen.Add(new JsonArray(s.X, s.Y));
        }

        Point control = s.Control(from, to);
        return new JsonObject { ["seen"] = seen, ["control"] = new JsonArray(WebRounding.HalfUp(control.X, 1), WebRounding.HalfUp(control.Y, 1)) };
    }
}
