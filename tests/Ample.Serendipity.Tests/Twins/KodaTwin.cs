using System.Text.Json.Nodes;
using System.Windows;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>How Koda moves, twin of web/lib/koda-presence.mjs, koda-strand.mjs, koda-tail.mjs and koda-vibe.mjs.</summary>
public sealed class KodaTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "koda";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["presence"] = Presence,
        ["strand"] = Strand,
        ["nearestOnRect"] = a => a["rect"] is var r
            ? At(KodaStrand.NearestOnRect(new Rect(new Point(r.Num("left"), r.Num("top")), new Point(r.Num("right"), r.Num("bottom"))), Point(a["point"]))) : null,
        ["tailShapes"] = _ => TwinVectors.Map(KodaTail.Shapes, s => new JsonObject
        {
            ["a0"] = s.A0,
            ["bend"] = s.Bend,
            ["stiff"] = s.Stiff,
            ["amp"] = s.Amp,
            ["freq"] = s.Freq,
            ["phase"] = s.Phase,
        }),
        ["tail"] = Tail,
        ["vibe"] = Vibe,
    };

    private static Point Point(JsonNode? p) => new(p.Num("x"), p.Num("y"));

    private static JsonObject At(Point p) => new() { ["x"] = p.X, ["y"] = p.Y };

    private static JsonArray Presence(JsonObject a)
    {
        KodaPresence s = KodaPresence.Initial(a.Flag("hidden"), a.Flag("muted"));
        return TwinVectors.List(a.Words("steps"), step =>
        {
            s = step switch
            {
                "hide" => s.Hide(),
                "hid" => s.Hid(),
                "show" => s.Show(),
                "appeared" => s.Appeared(),
                "ready" => s.Ready(),
                _ => s with { Muted = step == "mute" },
            };
            return new JsonObject
            {
                ["place"] = s.Place.ToString().ToLowerInvariant(),
                ["muted"] = s.Muted,
                ["pending"] = s.Pending,
                ["bubble"] = s.MayOpenBubble,
                ["edge"] = s.AtEdge,
            };
        });
    }

    private static JsonArray Strand(JsonObject a)
    {
        KodaStrand s = new(Point(a["from"]), Point(a["to"]));
        return new([.. a.Items("steps", step =>
        {
            s.Step(Point(step["a"]), Point(step["b"]), step.Num("dt"), step.Num("slack", 0.2));
            return new JsonObject { ["x"] = s.X, ["y"] = s.Y };
        })]);
    }

    // the outline after every step, as the path that is drawn
    private static JsonArray Tail(JsonObject a)
    {
        KodaTail tail = new(a.Num("x"), a.Num("y"));
        return new([.. a.Items("steps", s =>
        {
            tail.Step(s.Num("bx"), s.Num("by"), s.Num("rot"), s.Num("t"), s.Num("dx"), s.Num("dy"), KodaTail.Shapes[s.Word("shape")], s.Flag("still"));
            return JsonValue.Create(tail.OutlinePath());
        })]);
    }

    // the state after every run of [level, milliseconds per frame, frames]
    private static JsonArray Vibe(JsonObject a)
    {
        KodaVibe s = new();
        return new([.. a.Items("runs", run =>
        {
            for (int i = 0; i < run[2]!.GetValue<int>(); i++) s.Step(run[0]!.GetValue<double>(), run[1]!.GetValue<double>());
            (double lift, double squash, double lean) = s.Pose(a.Flag("soft"));
            return new JsonObject
            {
                ["active"] = s.Active, ["amp"] = s.Amp, ["pulse"] = s.Pulse, ["lean"] = s.Lean, ["period"] = s.Period,
                ["pose"] = new JsonObject { ["lift"] = lift, ["squash"] = squash, ["lean"] = lean },
            };
        })]);
    }
}
