using System.Text.Json.Nodes;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Screens;
using Ample.Serendipity.Tests.MidiLive;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What a Launchkey does in AMPLE, step by step, twin of web/lib/launchkey-surface.mjs.</summary>
public sealed class LaunchkeySurfaceTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "launchkey-surface";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["story"] = Story,
    };

    private static JsonArray Story(JsonObject a)
    {
        JsonNode song = a["studio"]!, start = a["transport"]!;
        FakeLaunchkeyStudio studio = new()
        {
            Block = song.Text("block"),
            BeatsPerBar = song.Num("beatsPerBar"),
            Scale = RollScale.Parse(song.Text("scale")),
            Loop = song.Text("loop"),
            PlaysOwn = song["own"]?.GetValue<bool>(),
            Drums = song["drums"]?.AsObject().ToDictionary(d => int.Parse(d.Key, System.Globalization.CultureInfo.InvariantCulture), d => d.Value!.GetValue<int>()) ?? [],
            Clips = song["clips"] is { } set ? new(set.Items("lanes", Lane), set.Items("scenes", s => new LaunchkeyScene(Word(s, 0), Word(s, 1), State(s, 2)))) : null,
            Sections = song.Items("sections", s => new LaunchkeySection(Word(s, 0), TwinVectors.Number(s[1]!))),
            IsPlaying = start.Flag("playing"),
            IsRecording = start.Flag("recording"),
            Tempo = start.Num("tempo"),
            PositionBeats = start.Num("position"),
        };
        foreach (LaunchkeyKnobPage page in studio.Pages.Keys)
        {
            studio.Pages[page].AddRange(song.Items(LaunchkeyTwin.Small(page), Knob));
        }

        foreach ((string at, JsonNode? k) in song["mapped"]?.AsObject() ?? [])
        {
            studio.Learned[int.Parse(at, System.Globalization.CultureInfo.InvariantCulture)] = new(Word(k!, 1), Word(k!, 0), Word(k!, 1), TwinVectors.Number(k![2]!), Word(k!, 3));
        }

        foreach ((string note, JsonNode? look) in song["looks"]?.AsObject() ?? [])
        {
            studio.Looks[int.Parse(note, System.Globalization.CultureInfo.InvariantCulture)] =
                new(look.Word("cell"), look.Word("name"), 0, (int)look.Num("lit"), (int)look.Num("dim"));
        }

        foreach ((string which, JsonNode? v) in song["volumes"]?.AsObject() ?? [])
        {
            studio.Volumes[which == "keys"] = new(Word(v!, 0), TwinVectors.Number(v![1]!), TwinVectors.Number(v![2]!), TwinVectors.Number(v![3]!));
        }

        LaunchkeySet? whole = studio.Clips;
        if (song.Flag("closed")) studio.Clips = null;
        studio.Take = TakeOf(song["take"]);
        long clock = 0;
        LaunchkeySurface surface = new(bytes => studio.Log.Add(Convert.ToHexString(bytes).ToLowerInvariant()), () => clock, true, studio, studio)
        {
            Display = a.Flag("text") ? DisplayMode.Text : DisplayMode.Off,
        };
        List<int> given = [.. song.Items("given", g => g.GetValue<int>())];
        surface.Given = given.Contains;
        JsonArray seen = [];
        foreach (JsonArray step in a.Items("steps", s => s.AsArray()))
        {
            studio.Log.Clear();
            switch (Word(step, 0))
            {
                case "at": clock = step[1]!.GetValue<int>(); break;
                case "perform": studio.Clips = step[1]!.GetValue<bool>() ? whole : null; break;
                case "take": studio.Take = TakeOf(step[1]); break;
                case "scale": studio.Scale = RollScale.Parse(step[1]?.GetValue<string>()); break;
                case "song": studio.Song(Word(step, 1), TwinVectors.Number(step[2]!)); break;
                case "do": surface.Handle(Event(step)); break;
                case "showMapped": surface.ShowMapped(step[1]!.GetValue<int>(), step[2]!.GetValue<int>()); break;
                case "connect": surface.Connect(); break;
                case "close": surface.Close(); break;
                default: surface.Poll(); break;
            }

            seen.Add(TwinVectors.List(studio.Log, line => JsonValue.Create(line)));
        }

        return seen;
    }

    // the key, the title, the name, the place, the value, and how many choices a list has
    private static LaunchkeyKnob Knob(JsonNode k) => new(Word(k, 0), Word(k, 1), Word(k, 2), TwinVectors.Number(k[3]!), Word(k, 4))
    {
        Steps = k.AsArray().Count > 5 ? k[5]!.GetValue<int>() : 0,
    };

    private static LaunchkeyTake? TakeOf(JsonNode? take) => take is null ? null : new((int)take.Num("bars"), take.Flag("playing"));

    private static LaunchkeyEvent Event(JsonArray step)
    {
        LaunchkeyEventKind kind = Enum.Parse<LaunchkeyEventKind>(Word(step, 1), true);
        int index = kind == LaunchkeyEventKind.Button ? (int)Enum.Parse<LaunchkeyButton>(Word(step, 2), true) : step[2]!.GetValue<int>();
        return new(kind, index, step[3]!.GetValue<int>());
    }

    private static LaunchkeyLane Lane(JsonNode lane) =>
        new(Word(lane, 0), [.. lane[1]!.AsArray().Select(c => new LaunchkeyClip(Word(c!, 0), (uint)c![1]!.GetValue<int>(), State(c, 2)))]);

    private static string Word(JsonNode list, int index) => list[index]!.GetValue<string>();

    private static LaunchkeyClipState State(JsonNode list, int index) => Enum.Parse<LaunchkeyClipState>(Word(list, index), true);
}
