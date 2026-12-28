using System.Globalization;
using System.Text.Json.Nodes;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Screens;
using Ample.Serendipity.Tests.Screens;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What the screens show and when, and the pace of a screen, twin of web/lib/screen-director.mjs and frame-pump.mjs.</summary>
public sealed class ScreenDirectorTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "screen-director";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["director"] = Director,
        ["pump"] = Pump,
        ["splashes"] = Splashes,
    };

    private static JsonArray Director(JsonObject a)
    {
        long clock = 0;
        FakeFeed feed = new();
        ScreenDirector director = new(feed, () => clock) { On = !a.Flag("off"), Eggs = a.Flag("eggs") };
        if (a["look"] is { } look) director.Splashes = (_, _) => new(Enum.Parse<SplashLook>(look.GetValue<string>(), true), 0);
        return Play(a, step =>
        {
            string W(int i) => step[i]!.GetValue<string>();
            switch (W(0))
            {
                case "set":
                    Set(feed, W(1), step[2]);
                    return string.Empty;
                case "at":
                    clock = step[1]!.GetValue<int>();
                    director.Poll();
                    break;
                case "splash": director.Splash(W(1), W(2), W(3)); break;
                case "taken": director.Taken(step[1]!.GetValue<int>()); break;
                case "touch": director.Touch(); break;
                case "key": director.Key(step[1]!.GetValue<int>()); break;
                case "held":
                    director.Held = step[1]!.GetValue<bool>();
                    return string.Create(CultureInfo.InvariantCulture, $"{LaunchkeyTwin.Small(director.Model.Kind)} {director.Model.Fresh} {director.Model.Over}");
                case "choice":
                    director.Choice(W(1), W(2), step.Count > 3 && step[3]!.GetValue<bool>(), step.Count > 4 ? W(4) : string.Empty, step.Count > 5 ? W(5) : string.Empty);
                    break;
                case "scrolls":
                    director.Scrolls = step[1]!.GetValue<bool>();
                    return string.Empty;
                case "since":
                    ScreenModel seen = director.Model;
                    string stage = seen.Stage == LiveStage.NoEffects ? "noEffects" : LaunchkeyTwin.Small(seen.Stage), place = seen.Place.Length > 0 ? " " + seen.Place : string.Empty;
                    return string.Create(CultureInfo.InvariantCulture, $"{seen.TitleSince} {seen.NameSince} {seen.ValueSince} {stage}{place}");
                case "knob": director.Knob(W(1), W(2), W(3), TwinVectors.Number(step[4]!), [], string.Empty); break;
                case "place": director.Place(W(1), W(2), W(3)); break;
                case "message": director.Message(W(1), W(2), W(3)); break;
                case "strike": director.Strike(step[1]!.GetValue<int>(), step[2]!.GetValue<bool>(), W(3)); break;
                default: throw new ArgumentException("no step " + W(0));
            }

            ScreenModel m = director.Model;
            string more = m.Kind switch
            {
                ScreenKind.Splash when m.Look != SplashLook.Logo => " " + SplashLooks.IdOf(m.Look),
                ScreenKind.Count => " " + m.Count.ToString(CultureInfo.InvariantCulture),
                ScreenKind.Record => " " + Math.Round(m.Length, 2).ToString(CultureInfo.InvariantCulture),
                ScreenKind.Drums => string.Create(CultureInfo.InvariantCulture, $" {m.Name} {m.Lit}"),
                ScreenKind.Perform => $" {m.Name} {(m.Playing ? "playing" : "waiting")}",
                _ => string.Empty,
            };
            return $"{LaunchkeyTwin.Small(m.Kind)}{more}|{director.Text.Title}/{director.Text.Name}/{director.Text.Value}";
        });
    }

    private static void Set(FakeFeed feed, string name, JsonNode? value)
    {
        switch (name)
        {
            case "block": feed.Block = value?.GetValue<string>(); break;
            case "song": feed.Song = value?.GetValue<string>(); break;
            case "sound": feed.Sound = value?.GetValue<string>(); break;
            case "stage": feed.Stage = Enum.Parse<LiveStage>(value!.GetValue<string>(), true); break;
            case "tempo": feed.Tempo = TwinVectors.Number(value!); break;
            case "playing": feed.Playing = value!.GetValue<bool>(); break;
            case "recording": feed.Recording = value!.GetValue<bool>(); break;
            case "countIn": feed.CountIn = TwinVectors.Number(value!); break;
            case "waiting": feed.Waiting = value is null ? null : new ScreenClip(value.Word("id"), value.Word("name"), value.Word("lane")); break;
            case "plays": feed.Plays = [.. value!.AsArray().Select(v => v!.GetValue<string>())]; break;
            default: throw new ArgumentException("no field " + name);
        }
    }

    private static JsonArray Splashes(JsonObject a)
    {
        DateTime clock = default;
        int dice = 0;
        DisplaySettings settings = new();
        foreach ((string name, JsonNode? value) in a["settings"]?.AsObject() ?? [])
        {
            switch (name)
            {
                case "splash": settings.Splash = value!.GetValue<string>(); break;
                case "easterEggs": settings.EasterEggs = value!.GetValue<bool>(); break;
                case "starts": settings.Starts = value!.GetValue<int>(); break;
                case "lastSplash": settings.LastSplash = value!.GetValue<string>(); break;
                default: throw new ArgumentException("no setting " + name);
            }
        }

        SplashChooser chooser = new(settings, () => clock, _ => dice);
        return Play(a, step =>
        {
            string shown = string.Empty;
            switch (step[0]!.GetValue<string>())
            {
                case "start": chooser.CountStart(); break;
                case "at": clock = DateTime.Parse(step[1]!.GetValue<string>(), CultureInfo.InvariantCulture); break;
                default:
                    dice = step.Count > 3 ? step[3]!.GetValue<int>() : 0;
                    (SplashLook look, int count) = chooser.Next(step[1]!.GetValue<bool>(), step[2]!.GetValue<bool>());
                    shown = string.Create(CultureInfo.InvariantCulture, $"{SplashLooks.IdOf(look)} {count} ");
                    break;
            }

            return string.Create(CultureInfo.InvariantCulture, $"{shown}{settings.Starts} {settings.LastSplash}|{settings.LastNight}");
        });
    }

    private static JsonArray Pump(JsonObject a)
    {
        long clock = 0;
        List<string> names = [];
        FakeScreen screen = new(128, 64) { Answers = a.Flag("answers"), RefreshMs = a["refresh"]?.GetValue<int>() ?? 0 };
        using FramePump pump = new(screen, () => clock);
        return Play(a, step =>
        {
            switch (step[0]!.GetValue<string>())
            {
                case "show":
                    names.Add(step[1]!.GetValue<string>());
                    ScreenModel named = Named(names[^1]);
                    if (step.Count > 2) (named.Fresh, named.Over) = (step[2]!.GetValue<int>(), step[3]!.GetValue<int>());
                    pump.Show(named, ScreenContent.Picture, default);
                    return string.Empty;
                case "scroll": pump.Show(new() { Kind = ScreenKind.Choice, Name = step[1]!.GetValue<string>(), Scrolls = true }, ScreenContent.Picture, default); return string.Empty;
                case "none": pump.Show(new(), ScreenContent.None, default); return string.Empty;
                case "ready": screen.Answer(); return string.Empty;
                case "gone": screen.Gone = true; return string.Empty;
                case "close": pump.Dispose(); return string.Empty;
                case "last": return names.First(name => Drawn(name).Same(screen.Frames[^1]));
            }

            clock = step[1]!.GetValue<int>();
            int wait = pump.Tick();
            string cleared = screen.Cleared > 0 ? " cleared " + screen.Cleared.ToString(CultureInfo.InvariantCulture) : string.Empty;
            string over = screen.Tried > 0 ? " over " + screen.Tried.ToString(CultureInfo.InvariantCulture) : string.Empty;
            return string.Create(CultureInfo.InvariantCulture, $"{pump.Sent} {wait}{(pump.Silent ? " silent" : string.Empty)}{cleared}{over}");
        });
    }

    private static JsonArray Play(JsonObject a, Func<JsonArray, string> does) => TwinVectors.List(a.Items("steps", s => s.AsArray()), step => JsonValue.Create(does(step)));

    private static ScreenModel Named(string name) => new() { Kind = ScreenKind.Rest, Name = name };

    private static PixelCanvas Drawn(string name)
    {
        PixelCanvas canvas = new(128, 64);
        new ScreenPainter().Draw(canvas, Named(name), 0);
        return canvas;
    }
}
