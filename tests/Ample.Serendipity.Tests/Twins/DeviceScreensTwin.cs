using System.Text.Json.Nodes;
using Ample.Serendipity.Screens;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The one-bit canvas, the letters, the curves and the screens of a device, twin of web/lib/pixel-canvas.mjs, pixel-font.mjs, device-curves.mjs and device-screens.mjs.</summary>
public sealed class DeviceScreensTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "device-screens";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["canvas"] = Canvas,
        ["text"] = Text,
        ["width"] = a => PixelFont.Width(PixelFont.Shape(a.Word("text")), Size(a)),
        ["curve"] = Curve,
        ["screen"] = Screen,
    };

    /// <summary>The model a case writes down: its fields by their name in the web, and a curve as the values of a block and the one that moves.</summary>
    /// <param name="a">The fields.</param>
    /// <returns>The model.</returns>
    internal static ScreenModel ModelOf(JsonNode a)
    {
        ScreenModel model = new()
        {
            Kind = Enum.Parse<ScreenKind>(a.Word("kind"), true),
            Title = a.Word("title"),
            Name = a.Word("name"),
            Value = a.Word("value"),
            Norm = a.Num("norm"),
            Tempo = a.Num("tempo", 120),
            Beat = a.Num("beat"),
            BeatsPerBar = a.Num("beatsPerBar", 4),
            Left = a.Num("left"),
            Right = a.Num("right"),
            Playing = a.Flag("playing"),
            Count = a.Whole("count"),
            Length = a.Num("length"),
            Marked = a.Whole("marked", -1),
            Lit = a.Whole("lit"),
            Cells = a.Words("cells"),
        };
        foreach (double bar in a.Items("bars", TwinVectors.Number)) model.Bars[model.BarCount++] = bar;
        if (a["curve"] is { } curve) model.Curve.Find(Values(curve), curve.Word("moving"));
        return model;
    }

    private static List<ScreenValue> Values(JsonNode a) => a.Items("all", v => new ScreenValue(v[0]!.GetValue<string>(), TwinVectors.Number(v[1]!), v[2]!.GetValue<string>()));

    private static PixelSize Size(JsonNode a) => Enum.Parse<PixelSize>(a.Word("size"), true);

    private static JsonArray Rows(PixelCanvas canvas) => TwinVectors.List(canvas.Rows(), row => JsonValue.Create(row));

    private static JsonArray Canvas(JsonObject a)
    {
        PixelCanvas canvas = new(a.Whole("width"), a.Whole("height"));
        foreach (JsonArray op in a.Items("ops", o => o.AsArray()))
        {
            int N(int i) => op[i]!.GetValue<int>();
            switch (op[0]!.GetValue<string>())
            {
                case "fill": canvas.Fill(N(1), N(2), N(3), N(4)); break;
                case "frame": canvas.Frame(N(1), N(2), N(3), N(4)); break;
                case "invert": canvas.Invert(N(1), N(2), N(3), N(4)); break;
                case "dither": canvas.Dither(N(1), N(2), N(3), N(4), N(5)); break;
                case "line": canvas.Line(N(1), N(2), N(3), N(4), N(5)); break;
                case "spot": canvas.Spot(N(1), N(2), N(3)); break;
                case "arc": canvas.Arc(N(1), N(2), N(3), N(4), N(5), N(6)); break;
                default: throw new ArgumentException("no shape " + op[0]);
            }
        }

        return Rows(canvas);
    }

    private static JsonArray Text(JsonObject a)
    {
        PixelCanvas canvas = new(a.Whole("width"), a.Whole("height"));
        PixelFont.Draw(canvas, 0, a.Whole("y"), PixelFont.Shape(a.Word("text")), Size(a), a.Whole("most", int.MaxValue));
        return Rows(canvas);
    }

    private static JsonObject Curve(JsonObject a)
    {
        ScreenCurve curve = new();
        curve.Find(Values(a), a.Word("moving"));
        return new()
        {
            ["kind"] = LaunchkeyTwin.Small(curve.Kind),
            ["mark"] = TwinVectors.Of(curve.Mark),
            ["heights"] = TwinVectors.List(a.Items("at", TwinVectors.Number), place => TwinVectors.Of(curve.At(place))),
        };
    }

    private static JsonObject Screen(JsonObject a)
    {
        PixelCanvas canvas = new(a.Whole("width"), a.Whole("height"));
        ScreenPainter painter = new();
        if (a["lines"] is { } lines) painter.Text(canvas, lines[0]!.GetValue<string>(), lines[1]!.GetValue<string>(), lines[2]!.GetValue<string>());
        else painter.Draw(canvas, ModelOf(a["model"]!), a.Whole("age"));
        JsonObject made = new() { ["hash"] = canvas.Hash() };
        if (a.Flag("rows")) made["rows"] = Rows(canvas);
        return made;
    }
}
