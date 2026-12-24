using System.Text.Json.Nodes;
using Ample.Audio.Mutable.Marbles;
using Ample.Audio.Random;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The marbles MIDI effect: the random section of Mutable Instruments Marbles (MIT, Emilie Gillet; <see cref="MarblesGenerator"/>) makes notes on the
/// song's grid. The module runs from the first beat of the song, whatever range is rendered, so a range gives the same notes as the whole song.
/// Without a block feeding its notes input it plays everywhere from <c>root</c>; with notes, each chord (the notes that start together) is a window in which it plays,
/// and the lowest note of the chord is the root there. Twin: web/lib/clientside-midi-marbles.mjs.
/// </summary>
internal static class MarblesNotes
{
    /// <summary>The words of <c>model</c>, in the order of <see cref="MarblesModel"/>.</summary>
    public static readonly string[] Models = ["coin", "clusters", "drums", "independent", "divider", "three-states", "markov"];

    /// <summary>The notes of the block (the transform of MidiEffects).</summary>
    public static IEnumerable<JsonObject> Transform(RenderRequest r, IReadOnlyList<JsonObject> notes, Func<string, string> text)
    {
        if (text("enabled") == "off")
        {
            yield break;
        }

        double step = text("rate") switch { "1/4" => 1.0, "1/16" => 0.25, "1/32" => 0.125, _ => 0.5 };
        float Percent(string name, int fallback) => Math.Clamp(AudioEffects.Read(text(name), fallback), 0, 100) / 100.0f;
        string dejaVuOn = text("deja-vu-on");
        float dejaVu = MarblesGenerator.DejaVuOfKnob(Percent("deja-vu", 0));
        int model = Array.IndexOf(Models, text("model"));
        MarblesSettings settings = new(
            (MarblesModel)Math.Max(0, model),
            Percent("t-bias", 50),
            Percent("jitter", 0),
            dejaVuOn is "x" ? 0.0f : dejaVu,
            dejaVuOn is "t" ? 0.0f : dejaVu,
            Math.Clamp(AudioEffects.Read(text("length"), 8), 1, 16),
            Percent("spread", 50),
            Percent("x-bias", 50),
            Percent("steps", 75),
            MarblesScale.Of(text("scale")),
            text("range") switch { "positive" => MarblesRange.Positive, "full" => MarblesRange.Full, _ => MarblesRange.Narrow });
        bool[] channels = text("voices") switch
        {
            "t1" => [true, false, false],
            "t2" => [false, true, false],
            "t3" => [false, false, true],
            "all" => [true, true, true],
            _ => [true, false, true],
        };
        int root = Math.Clamp(AudioEffects.Read(text("root"), 48), 0, 127);
        int gate = Math.Clamp(AudioEffects.Read(text("gate"), 50), 10, 100);
        int velocity = Math.Clamp(AudioEffects.Read(text("velocity"), 90), 1, 127);

        // the song's bar in thousandths of a beat (7/8 is 3.5 beats), and the windows of the notes that come in
        // (in a song that changes its meter every bar has its own length)
        ClipBars? song = r.Span?.Clock.ClipBars();
        long barMilli = song is null ? (long)Math.Floor((r.BeatsPerBarDecimal * 1000m) + 0.5m) : 0;
        long StartOf(int bar) => song is null ? (bar - 1) * barMilli : song.Start(bar) / 1000;
        bool fed = r.Inputs.ContainsKey("notes");
        List<(long Start, long End, int Root)> windows = Windows(notes, StartOf);
        int lastBar = r.FirstBar + r.BarCount - 1;
        int steps = (int)Math.Ceiling((double)StartOf(lastBar + 1) / 1000.0 / step);

        StableRng rng = new(r.Seed ^ 0x4D4152424C455321UL);
        uint seedT = (uint)(rng.Next() >> 32), seedX1 = (uint)(rng.Next() >> 32), seedX2 = (uint)(rng.Next() >> 32), seedX3 = (uint)(rng.Next() >> 32);
        List<MarblesEvent> events = MarblesGenerator.Run(settings, seedT, seedX1, seedX2, seedX3, steps, channels);
        List<(long At, int Channel, JsonObject Note)> made = [];
        foreach (MarblesEvent e in events)
        {
            long at = (long)Math.Floor((e.Position * step * 1000.0) + 0.5);
            int bar = song is null ? 1 + (int)(at / barMilli) : song.Place(at * 1000).Bar;
            if (bar < r.FirstBar || bar > lastBar)
            {
                continue;
            }

            int here = root;
            if (fed)
            {
                long start = -1;
                foreach ((long from, long to, int windowRoot) in windows)
                {
                    if (from <= at && at < to && from > start)
                    {
                        start = from;
                        here = windowRoot;
                    }
                }

                if (start < 0)
                {
                    continue;
                }
            }

            int semitones = (int)MathF.Floor((e.Pitch * 12.0f) + 0.5f);
            long length = Math.Max(10L, (long)Math.Floor((e.Spacing * step * gate * 10.0) + 0.5));
            made.Add((at, e.Channel, new JsonObject
            {
                ["bar"] = bar,
                ["pitch"] = Math.Clamp(here + semitones, 0, 127),
                ["beat"] = (at - StartOf(bar)) / 1000m,
                ["beats"] = length / 1000m,
                ["velocity"] = velocity,
            }));
        }

        foreach ((long _, int _, JsonObject note) in made.OrderBy(m => m.At).ThenBy(m => m.Channel))
        {
            yield return note;
        }
    }

    // a beat value (at most six places, as the notes of a clip carry) in thousandths, half up: through whole millionths, as the twin does
    private static long Milli(decimal beats) => (long)decimal.Floor((decimal.Round(beats * 1_000_000m, MidpointRounding.AwayFromZero) + 500m) / 1000m);

    // each group of notes that start together: from its start to its longest end, rooted at its lowest pitch
    private static List<(long Start, long End, int Root)> Windows(IReadOnlyList<JsonObject> notes, Func<int, long> startOf)
    {
        Dictionary<long, (long End, int Root)> groups = [];
        foreach (JsonObject note in notes)
        {
            int bar = note["bar"] is JsonValue b && b.TryGetValue(out int parsedBar) ? parsedBar : 1;
            decimal beat = note["beat"] is JsonValue v && v.TryGetValue(out decimal parsedBeat) ? parsedBeat : 0m;
            decimal beats = note["beats"] is JsonValue l && l.TryGetValue(out decimal parsedBeats) ? parsedBeats : 4m;
            int pitch = note["pitch"] is JsonValue p && p.TryGetValue(out int parsedPitch) ? parsedPitch : 60;
            long start = startOf(bar) + Milli(beat);
            long end = start + Milli(beats);
            groups[start] = groups.TryGetValue(start, out (long End, int Root) g) ? (Math.Max(g.End, end), Math.Min(g.Root, pitch)) : (end, pitch);
        }

        return [.. groups.Select(g => (g.Key, g.Value.End, g.Value.Root))];
    }
}
