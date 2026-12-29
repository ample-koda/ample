using System.Text.Json.Nodes;
using Ample.Serendipity.MidiLive;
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
        ["marquee"] = Moves,
        ["screen"] = Screen,
        ["splash"] = Splash,
        ["moves"] = StandsStill,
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
            TitleSince = a.Whole("titleSince"),
            NameSince = a.Whole("nameSince"),
            ValueSince = a.Whole("valueSince"),
            Scrolls = a.Flag("scrolls"),
            Place = a.Word("place"),
            Look = a["look"] is { } look ? Enum.Parse<SplashLook>(look.GetValue<string>(), true) : SplashLook.Logo,
            Stage = a["stage"] is { } stage ? Enum.Parse<LiveStage>(stage.GetValue<string>(), true) : LiveStage.None,
        };
        foreach (double bar in a.Items("bars", TwinVectors.Number)) model.Bars[model.BarCount++] = bar;
        if (a["curve"] is { } curve) model.Curve.Find(Values(curve), curve.Word("moving"));
        return model;
    }

    private static List<ScreenValue> Values(JsonNode a) => a.Items("all", v => new ScreenValue(v[0]!.GetValue<string>(), TwinVectors.Number(v[1]!), v[2]!.GetValue<string>()));

    private static PixelSize Size(JsonNode a) => Enum.Parse<PixelSize>(a.Word("size"), true);

    private static JsonArray Moves(JsonObject a)
    {
        int over = a.Whole("over");
        List<string> made = a.Items("at", ms => Marquee.At(over, ms!.GetValue<long>()) is var (offset, next) ? FormattableString.Invariant($"{offset} {next}") : string.Empty);
        made.Add(FormattableString.Invariant($"{Marquee.FirstPassMs(over)}"));
        return TwinVectors.List(made, one => JsonValue.Create(one));
    }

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

    // when a splash stops moving; the logo as the painter itself has it
    private static JsonArray StandsStill(JsonObject a) =>
        [ScreenPainter.SplashMoves, .. SplashLooks.Choices.Skip(1).Concat(SplashLooks.Eggs).Select(look => JsonValue.Create(ScreenPainter.MovesOf(look)))];

    // a splash: the hash of its picture every so many milliseconds
    private static JsonArray Splash(JsonObject a)
    {
        PixelCanvas canvas = new(a.Whole("width"), a.Whole("height"));
        ScreenPainter painter = new();
        ScreenModel model = ModelOf(a["model"]!);
        JsonArray made = [];
        for (int age = 0; age <= a.Whole("last"); age += a.Whole("every"))
        {
            painter.Draw(canvas, model, age);
            made.Add(JsonValue.Create(canvas.Hash()));
        }

        return made;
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
