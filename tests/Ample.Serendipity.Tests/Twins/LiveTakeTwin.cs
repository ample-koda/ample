using System.Text.Json.Nodes;
using Ample.Audio.Live;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>A take in the text of new clips, twin of web/lib/live-take.mjs: the messages go through <see cref="TakeBuilder"/>, <see cref="TakeEdit"/> and <see cref="TakeWriter"/>.</summary>
public sealed class LiveTakeTwin : TwinAdapter
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private static readonly string[] Written = ["offset", "notes", "bars", "bend", "bend_range", "modwheel", "volume", "expression", "pan", "sustain", "cc"];

    /// <inheritdoc/>
    public override string Topic => "live-take";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["clips"] = Clips,
        ["clock"] = Clock,
        ["take"] = Recorded,
        ["into"] = Into,
        ["place"] = Place,
        ["split"] = Split,
        ["plan"] = a => TakeWords.WithSound([.. a.Items("plans", p => (p["clip"]?.GetValue<string>(), new TakePlan(Enum.Parse<TakeWay>(p.Word("way"), true), p.Word("words"))))]),
        ["only"] = a => TakeWords.ClipOnly([.. a["clips"]!.AsArray().Select(c => c?.GetValue<string>())]),
        ["kitgain"] = a => Math.Round(LiveKitMaker.NotesGain(Parse($"composition \"t\" {{ ample 3 }}\n\ndrums d {{\n  kit {a.Word("kit")}\n}}\n").Blocks[0], null), 6),
        ["grid"] = Grid,
        ["connect"] = a => TakeSettings.ConnectOf(a.Word("setting"), a.Text("chosen"), a.Flag("atOnce")),
        ["value"] = a => ClipCurve.Value(a.Whole("value"), a.Word("unit")) / (double)ClipCurve.StepsOf(a.Word("unit")),
    };

    // samples of the player and questions, a tick is a millisecond; the answer of each
    private static JsonArray Clock(JsonObject a)
    {
        TakeClock clock = new(1000);
        return TwinVectors.List(a.Items("steps", s => s.AsArray()), step =>
        {
            double N(int i) => TwinVectors.Number(step[i]!);
            switch (step[0]!.GetValue<string>())
            {
                case "sample":
                    clock.Sample((long)N(1), N(2), N(3), LoopOf(step, 4));
                    return null;
                case "break":
                    clock.Break();
                    return null;
                case "beat": return Math.Round(clock.BeatAt((long)N(1)), 6);
                case "laps": return Math.Round(clock.LapsAt((long)N(1)), 6);
                case "covers": return clock.Covers((long)N(1), (long)N(2));
                case "end": return clock.EndOf((int)N(1));
                default: return clock.Stretch;
            }
        });
    }

    private static (double From, double To)? LoopOf(JsonArray sample, int at) =>
        sample.Count > at + 1 ? (TwinVectors.Number(sample[at]!), TwinVectors.Number(sample[at + 1]!)) : null;

    // a recording with a clock and a frame
    private static Take Recording(JsonObject a)
    {
        TakeClock clock = new(1000);
        foreach (JsonArray s in a.Items("samples", s => s.AsArray())) clock.Sample((long)TwinVectors.Number(s[0]!), TwinVectors.Number(s[1]!), TwinVectors.Number(s[2]!), LoopOf(s, 3));
        JsonNode? f = a["frame"];
        TakeFrame frame = new(a.Num("beatsPerBar"), f.Num("from"), f.Flag("inSong"))
        {
            LoopFrom = f.Num("loopFrom"),
            LoopTo = f.Num("loopTo"),
            PunchIn = f?["punchIn"] is null ? null : f.Num("punchIn"),
            PunchOut = f?["punchOut"] is null ? null : f.Num("punchOut"),
            Earlier = f.Num("earlier"),
            LatencyTicks = f.Whole("latency"),
        };
        return TakeBuilder.Build(a.Items("messages", m => Message(m.AsArray(), null)), clock, frame, a.Whole("end"));
    }

    private static JsonObject Recorded(JsonObject a)
    {
        Take take = Recording(a);
        TakePart part = take.Parts[0];
        return new()
        {
            ["firstBar"] = take.FirstBar,
            ["bars"] = take.Bars,
            ["laps"] = take.Laps,
            ["notes"] = TwinVectors.List(part.Notes, n => new JsonArray(Math.Round(n.Start, 6), Math.Round(n.Length, 6), n.Pitch, n.Lap)),
            ["lanes"] = TwinVectors.List(part.Lanes, l => new JsonArray([l.Number, l.Initial, .. l.Points.Select(p => new JsonArray(Math.Round(p.Beat, 6), p.Value, p.Lap))])),
        };
    }

    // the chosen bars and layer of a take in the clip that is chosen
    private static JsonObject Into(JsonObject a)
    {
        double bar = a.Num("beatsPerBar");
        string place = a["at"] is null ? string.Empty : $" at {a.Whole("at")} for 8";
        string lines = string.Concat(a["clip"]!.AsObject().Select(p => $"  {p.Key} {p.Value!.GetValue<string>()}\n"));
        string song = $"composition \"t\" {{ ample 3 tempo 120 meter {(bar == 3 ? "3/4" : "4/4")} master-seed 1 }}\n\nmidi-clip had{place} {{\n{lines}}}\n";
        JsonNode? choice = a["choice"];
        TakeChoice kept = new() { Lap = choice?["lap"] is null ? null : choice.Whole("lap"), FromBar = choice.Whole("fromBar"), ToBar = choice.Whole("toBar", int.MaxValue) };
        TakeWritten written = new TakeWriter(Parse, Spec, () => new ParseOptions()).Write(song, TakeEdit.Keep(Recording(a), kept), "had", a.Flag("replace"), 2);
        JsonObject made = Values(Parse(written.Text ?? throw new InvalidOperationException(written.Error)).Blocks.First(b => b.Name == written.Clips.Single().Clip));
        if (made["clip"]!.GetValue<string>() != "had") throw new InvalidOperationException("it went into " + made["clip"]);
        made.Remove("clip");
        return made;
    }

    // what was hit on the pads, as the parts that go into the song
    private static JsonArray Split(JsonObject a)
    {
        AmpleDocument doc = Parse($"composition \"t\" {{ ample 3 }}\n\ndrums d {{\n  kit {a.Word("kit")}\n  map \"{a.Word("map")}\"\n}}\n");
        KeptPart part = new(LiveTarget.Drums, "d", [.. a["hits"]!.AsArray().Select((p, i) => new KeptNote(i, 0.5, p!.GetValue<int>(), 100))], [], 0, 4, false);
        return TwinVectors.List(TakeWriter.Split(doc, [part], new TakeSounds(0)), p => new JsonArray(p.Own, new JsonArray([.. p.Notes.Select(n => (JsonNode)n.Pitch)])));
    }

    // the clip a part goes into, or null for a new one
    private static JsonNode? Place(JsonObject a)
    {
        static string BlockText(JsonObject b)
        {
            string parts = string.Join(", ", b["parts"]?.AsArray().Select(p => $"{p![0]} for {p[1]}") ?? []);
            string flags = string.Concat(b["flags"]?.AsArray().Select(f => " " + f!.GetValue<string>()) ?? []);
            string values = string.Concat(b["params"]?.AsObject().Select(p => $"  {p.Key} {p.Value!.GetValue<string>()}\n") ?? []);
            string from = b["from"] is { } clip ? $"  from {clip.GetValue<string>()}.notes -> notes\n" : string.Empty;
            return $"{b.Word("type")} {b.Word("name")}{(parts.Length > 0 ? " at " + parts : string.Empty)}{flags} {{\n{values}{from}}}\n";
        }

        string meter = a.Num("beatsPerBar") == 3 ? "3/4" : "4/4";
        string song = $"composition \"t\" {{ ample 3 tempo 120 meter {meter} master-seed 1 }}\n\n" + string.Concat(a.Items("blocks", b => BlockText(b.AsObject())));
        AmpleDocument doc = Parse(song);
        double from = a.Num("at");
        IReadOnlyList<KeptLane> lanes = a.Flag("controllers") ? [new KeptLane(1, 0, [(from + 1, 64)])] : [];
        LiveTarget target = a.Flag("drums") ? LiveTarget.Drums : LiveTarget.Melody;
        KeptPart part = new(target, a["sounded"]?.GetValue<string>(), [new KeptNote(from, 1, 60, 100)], lanes, from, from + a.Num("beatsPerBar"), a.Flag("inSong"));
        return TakeWriter.PlaceOf(doc, Spec, part, a["chosen"]?.GetValue<string>(), null, a.Flag("withSound") ? new TakeSounds(0) : null);
    }

    private static JsonArray Grid(JsonObject a)
    {
        TakeChoice choice = new() { Grid = a.Num("grid"), Strength = a.Num("strength", 100) / 100, Swing = a.Whole("swing") };
        (double start, double length) = TakeEdit.Quantized(a.Num("start"), a.Num("length"), choice);
        return new(Math.Round(start, 9), Math.Round(length, 9));
    }

    private static JsonArray Clips(JsonObject a)
    {
        string? player = a.Text("player");
        double bar = a.Num("beatsPerBar");
        string head = $"composition \"t\" {{ ample 3 tempo 120 meter {(bar == 3 ? "3/4" : "4/4")} master-seed 1 }}\n\n" + (player is null ? string.Empty : player + " lead {\n}\n");
        List<RoutedMidi> messages = a.Items("messages", m => Message(m.AsArray(), player is null ? null : "lead"));
        TakeClock clock = TakeClock.Fixed(1000, 0, 0, a.Num("tempo"));   // a tick is a millisecond
        Take take = TakeBuilder.Build(messages, clock, new TakeFrame(bar, 0, false), a.Whole("end"));
        JsonNode? choice = a["choice"];
        TakeChoice kept = new() { FromBar = choice.Whole("fromBar"), ToBar = choice.Whole("toBar", int.MaxValue), Grid = choice.Num("grid") };
        TakeWritten written = new TakeWriter(Parse, Spec, () => new ParseOptions()).Write(head, TakeEdit.Keep(take, kept), null, false, a.Num("bendRange", 2));
        AmpleDocument song = Parse(written.Text ?? throw new InvalidOperationException(written.Error));
        return TwinVectors.List(written.Clips, c => Values(song.Blocks.First(b => b.Name == c.Clip)));
    }

    private static JsonObject Values(BlockNode clip)
    {
        JsonObject made = new() { ["clip"] = clip.Name };
        foreach (string name in Written)
        {
            if (clip.Parameters.LastOrDefault(p => p.Name == name) is { } parameter) made[name] = parameter.Value.Trim().Trim('"');
        }

        return made;
    }

    private static RoutedMidi Message(JsonArray m, string? block)
    {
        LiveMidiKind kind = m[1]!.GetValue<string>() switch
        {
            "on" => LiveMidiKind.NoteOn,
            "off" => LiveMidiKind.NoteOff,
            "pressure" => LiveMidiKind.PolyPressure,
            "channel-pressure" => LiveMidiKind.ChannelPressure,
            "control" => LiveMidiKind.Control,
            _ => LiveMidiKind.Bend,
        };
        int channel = m.Count > 4 ? m[4]!.GetValue<int>() : 1;
        bool drums = m.Count > 5 && m[5]!.GetValue<bool>();
        return new(new("keys", kind, channel, m[2]!.GetValue<int>(), m[3]!.GetValue<int>(), m[0]!.GetValue<int>()), drums ? LiveTarget.Drums : LiveTarget.Melody, drums ? null : block);
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
}
