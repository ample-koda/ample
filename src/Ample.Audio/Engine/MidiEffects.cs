using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Random;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The MIDI effect blocks: they take the notes of a block (<c>notes</c>, JSON with a bar, pitch, beat, length and velocity per note) and give new notes, so they sit between a clip
/// and an instrument. Integer maths and the stable PRNG only, so the result is the same everywhere.
/// </summary>
public static class MidiEffects
{
    /// <summary>Gets the MIDI effect renderers.</summary>
    public static IReadOnlyList<IBlockRenderer> All { get; } =
    [
        new MidiFx("transpose", "1", Transpose),
        new MidiFx("midi-humanize", "2", Humanize),
        new MidiFx("quantize", "2", Quantize),
        new MidiFx("arpeggiator", "2", Arpeggio),
        new MidiFx("strum", "2", Strum),
        new MidiFx("chord", "1", ChordNotes),
        new MidiFx("marbles", "1", MarblesNotes.Transform),
//REGISTER
    ];

    private delegate IEnumerable<JsonObject> Transform(RenderRequest request, IReadOnlyList<JsonObject> notes, Func<string, string> text);

    private sealed class MidiFx(string blockType, string version, Transform transform) : IBlockRenderer
    {
        public string BlockType => blockType;

        public string Id => "builtin." + blockType;

        public string Version => version;

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
            JsonObject root = r.Inputs.TryGetValue("notes", out byte[]? bytes) && JsonNode.Parse(bytes) is JsonObject parsed ? parsed : [];
            if (Text("enabled") == "off" && r.Inputs.TryGetValue("notes", out byte[]? original))
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("notes", original)]);
            }

            List<JsonObject> notes = [.. (root["notes"] as JsonArray ?? []).OfType<JsonObject>().Select(n => (JsonObject)n.DeepClone())];
            JsonArray result = [];
            foreach (JsonObject note in transform(r, notes, Text))
            {
                result.Add(note);
            }

            JsonObject output = [];
            foreach (KeyValuePair<string, JsonNode?> property in root)
            {
                if (property.Key != "notes")
                {
                    output[property.Key] = property.Value?.DeepClone();
                }
            }

            output["notes"] = result;
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("notes", Encoding.UTF8.GetBytes(output.ToJsonString()))]);
        }
    }

    private static int Int(string text, int fallback) => AudioEffects.Read(text, fallback);

    private static decimal Beat(JsonObject note, string property, decimal fallback) => note[property] is JsonValue value && value.TryGetValue(out decimal d) ? d : fallback;

    /// <summary>The bars of the notes: all as long as the first, or as the song has them when it changes its meter.</summary>
    /// <param name="Each">The quarter notes of a bar.</param>
    /// <param name="Song">The bars of a song that changes its meter, or null.</param>
    private readonly record struct Meter(decimal Each, ClipBars? Song)
    {
        public static Meter Of(RenderRequest r) => r.Span is { } span ? new((decimal)r.BeatsOf(1), span.Clock.ClipBars()) : new(r.BeatsPerBarDecimal, null);

        public decimal Start(int bar) => Song is null ? (bar - 1) * Each : Song.Start(bar) / 1_000_000m;

        public decimal Length(int bar) => Song is null ? Each : Song.Length(bar) / 1_000_000m;

        // a place counted from the start of a bar, which may lie in a later one
        public (int Bar, long In) Place(int bar, long micros)
        {
            if (Song is null) throw new InvalidOperationException("Only for a song that changes its meter.");
            return Song.Place(Song.Start(bar) + micros);
        }
    }

    private static int BarOf(JsonObject note) => note["bar"]?.GetValue<int>() ?? 1;

    private static JsonObject Moved(JsonObject note, int pitch)
    {
        note["pitch"] = Math.Clamp(pitch, 0, 127);
        return note;
    }

    // transpose: every pitch moves by the number of semitones
    private static IEnumerable<JsonObject> Transpose(RenderRequest r, IReadOnlyList<JsonObject> notes, Func<string, string> text)
    {
        int semitones = Math.Clamp(Int(text("semitones"), 0), -48, 48);
        foreach (JsonObject note in notes)
        {
            yield return Moved(note, (note["pitch"]?.GetValue<int>() ?? 60) + semitones);
        }
    }

    // midi-humanize: a little deterministic variation of the velocity and of the start of each note (the same song always gets the same variation)
    private static IEnumerable<JsonObject> Humanize(RenderRequest r, IReadOnlyList<JsonObject> notes, Func<string, string> text)
    {
        int velocity = Math.Clamp(Int(text("velocity"), 10), 0, 60);
        int timing = Math.Clamp(Int(text("timing"), 20), 0, 200);      // thousandths of a beat
        StableRng rng = new(r.Seed ^ 0x48554D414E495A45UL);
        // ties join (ample 2): a tied piece stays where it is and the note it continues keeps its end, so the note is held over the bar line;
        // restrike (an ample 1 block without the word, as 0.1.32) moves the piece like any other note
        Dictionary<JsonObject, JsonObject> continued = KeepsTies(r) ? Continued(notes, Meter.Of(r)) : new(ReferenceEqualityComparer.Instance);
        HashSet<JsonObject> heads = new(continued.Values, ReferenceEqualityComparer.Instance);
        foreach (JsonObject note in notes)
        {
            int dv = (int)(rng.Next() >> 40) % ((2 * velocity) + 1) - velocity;
            int dt = (int)(rng.Next() >> 40) % ((2 * timing) + 1) - timing;
            if (continued.ContainsKey(note))
            {
                yield return note;
                continue;
            }

            note["velocity"] = Math.Clamp((note["velocity"]?.GetValue<int>() ?? 96) + dv, 1, 127);
            decimal was = Beat(note, "beat", 0), beat = Math.Clamp(was + (dt / 1000m), 0m, LastBeat(r, text, note, 0.01m));
            note["beat"] = beat;
            note.Remove("tick");
            if (heads.Contains(note))
            {
                note["beats"] = Beat(note, "beats", 4) - (beat - was);
                note.Remove("ticks");
            }

            yield return note;
        }
    }

    // the latest start a moved note may get: just before the end of the song's bar; meter ample-legacy-v0.1.32, or an ample 1 song that does not say meter,
    // keeps four beats, as 0.1.32 did
    private static decimal LastBeat(RenderRequest r, Func<string, string> text, JsonObject note, decimal step) =>
        (text("meter") == "ample-legacy-v0.1.32" || (AmpleVersions.OfBlock(r.Block, r.AmpleVersion) < 2 && r.Block.Parameters.All(p => p.Name != "meter"))
            ? 4m
            : r.Span is null ? r.BeatsPerBarDecimal : (decimal)r.BeatsOf(BarOf(note))) - step;

    // quantize: starts (and lengths) move to the nearest step of a grid, by a strength
    private static IEnumerable<JsonObject> Quantize(RenderRequest r, IReadOnlyList<JsonObject> notes, Func<string, string> text)
    {
        decimal grid = text("grid") switch { "1/4" => 1m, "1/8" => 0.5m, "1/32" => 0.125m, "1/8t" => 1m / 3m, _ => 0.25m };
        decimal strength = Math.Clamp(Decibels.Hundredths(text("strength"), 10000), 0, 10000) / 100m;
        foreach (JsonObject note in notes)
        {
            decimal beat = Beat(note, "beat", 0), length = Beat(note, "beats", 1);
            decimal snapped = Math.Round(beat / grid, MidpointRounding.AwayFromZero) * grid;
            decimal newBeat = Math.Clamp(Math.Round(beat + ((snapped - beat) * strength / 100m), 3), 0m, LastBeat(r, text, note, 0.001m));
            note["beat"] = newBeat;
            note.Remove("tick");
            if (text("lengths") == "on")
            {
                decimal snappedLength = Math.Max(grid, Math.Round(length / grid, MidpointRounding.AwayFromZero) * grid);
                note["beats"] = Math.Round(length + ((snappedLength - length) * strength / 100m), 3);
                note.Remove("ticks");
            }

            yield return note;
        }
    }

    // whether an arpeggiator passes the tie mark of a tied piece on to its steps: its own ties word, or its version when it has none (ample 1: join, as 0.1.32)
    internal static bool ArpJoinsTies(RenderRequest r) =>
        r.Block.Parameters.LastOrDefault(p => p.Name == "ties")?.Value.Trim().Trim('"') is { Length: > 0 } word
            ? word == "join"
            : AmpleVersions.OfBlock(r.Block, r.AmpleVersion) < 2;

    // whether a strum or a humanize keeps a tied piece with the note it continues: its own ties word, or its version when it has none (ample 1: restrike,
    // as 0.1.32, which moved the piece like any other note, so it was struck again)
    internal static bool KeepsTies(RenderRequest r) =>
        r.Block.Parameters.LastOrDefault(p => p.Name == "ties")?.Value.Trim().Trim('"') is { Length: > 0 } word
            ? word != "restrike"
            : AmpleVersions.OfBlock(r.Block, r.AmpleVersion) >= 2;

    private static decimal At(JsonObject n, Meter meter) => meter.Start(BarOf(n)) + Beat(n, "beat", 0);

    // the tied pieces that continue a note, each with that note: the note of the same pitch and channel that ends where the piece starts
    private static Dictionary<JsonObject, JsonObject> Continued(IReadOnlyList<JsonObject> notes, Meter meter)
    {
        static int Channel(JsonObject n) => n["channel"] is JsonValue c && c.TryGetValue(out int v) ? v : 0;
        Dictionary<JsonObject, JsonObject> pieces = new(ReferenceEqualityComparer.Instance);
        List<JsonObject> seen = [];
        foreach (JsonObject note in notes.OrderBy(n => At(n, meter)))
        {
            bool tied = note["tie"] is JsonValue t && t.TryGetValue(out bool isTie) && isTie;
            decimal at = At(note, meter);
            int pitch = note["pitch"]?.GetValue<int>() ?? 60;
            JsonObject? head = tied
                ? seen.LastOrDefault(k => (k["pitch"]?.GetValue<int>() ?? 60) == pitch && Channel(k) == Channel(note) && Math.Abs(At(k, meter) + Beat(k, "beats", 4) - at) < 0.000001m)
                : null;
            if (head is not null) pieces[note] = head;
            seen.Add(note);
        }

        return pieces;
    }

    // the notes with every tied piece joined to the note it continues (the piece is dropped, the note held longer)
    private static List<JsonObject> JoinTied(IReadOnlyList<JsonObject> notes, Meter meter)
    {
        Dictionary<JsonObject, JsonObject> continued = Continued(notes, meter);
        Dictionary<JsonObject, JsonObject> first = new(ReferenceEqualityComparer.Instance);
        List<JsonObject> kept = [];
        foreach (JsonObject note in notes.OrderBy(n => At(n, meter)))
        {
            if (!continued.TryGetValue(note, out JsonObject? head))
            {
                kept.Add(note);
                continue;
            }

            JsonObject held = first.GetValueOrDefault(head) ?? head;
            first[note] = held;
            held["beats"] = Beat(held, "beats", 4) + Beat(note, "beats", 4);
            held.Remove("ticks");
        }

        return kept;
    }

    private static int UpDown(int i, int count)
    {
        int cycle = Math.Max(1, (count * 2) - 2), position = i % cycle;
        return position < count ? position : cycle - position;
    }

    // arpeggiator: the notes that start together (a chord) become a run of single notes, one per step, up, down, up and down or in a stable random order
    private static IEnumerable<JsonObject> Arpeggio(RenderRequest r, IReadOnlyList<JsonObject> notes, Func<string, string> text)
    {
        decimal step = text("rate") switch { "1/4" => 1m, "1/8" => 0.5m, "1/32" => 0.125m, _ => 0.25m };
        int octaves = Math.Clamp(Int(text("octaves"), 1), 1, 4);
        decimal gate = Math.Clamp(Decibels.Hundredths(text("gate"), 8000), 1000, 10000) / 100m;
        string pattern = text("pattern");
        StableRng rng = new(r.Seed ^ 0x415250454747494FUL);
        // ties join (an ample 1 arpeggiator without the word, as 0.1.32): every step is a copy of the first note of its group, its tie mark too, so the steps
        // made from a tied piece go on with each other; restrike: a tied piece first joins the note it continues, the run goes on over the bar line and no
        // step carries a tie mark (owner, 2026-12-07)
        bool join = ArpJoinsTies(r);
        Meter meter = Meter.Of(r);
        IEnumerable<IGrouping<(int Bar, decimal Beat), JsonObject>> chords = (join ? notes : JoinTied(notes, meter))
            .GroupBy(n => (n["bar"]?.GetValue<int>() ?? 1, Beat(n, "beat", 0)))
            .OrderBy(g => g.Key.Item1)
            .ThenBy(g => g.Key.Item2);
        foreach (IGrouping<(int Bar, decimal Beat), JsonObject> chord in chords)
        {
            int[] pitches = [.. chord.Select(n => n["pitch"]?.GetValue<int>() ?? 60).Distinct().Order()];
            List<int> pool = [.. Enumerable.Range(0, octaves).SelectMany(o => pitches.Select(p => p + (12 * o)))];
            JsonObject template = chord.First();
            decimal total = Beat(template, "beats", 4), start = chord.Key.Beat;
            int count = (int)Math.Floor(total / step);
            decimal barEnd = meter.Song is null ? 4m : meter.Length(chord.Key.Bar);
            for (int i = 0; i < count && (!join || start + (i * step) < barEnd); i++)
            {
                int index = pattern switch
                {
                    "down" => pool.Count - 1 - (i % pool.Count),
                    "updown" => UpDown(i, pool.Count),
                    "random" => (int)(rng.Next() >> 40) % pool.Count,
                    _ => i % pool.Count,
                };
                JsonObject note = (JsonObject)template.DeepClone();
                note["pitch"] = Math.Clamp(pool[index], 0, 127);
                decimal at = start + (i * step);
                if (join)
                {
                    note["beat"] = at;
                }
                else if (meter.Song is null)
                {
                    int bars = (int)Math.Floor(at / meter.Each);
                    if (bars > 0) note["bar"] = chord.Key.Bar + bars;
                    note["beat"] = at - (bars * meter.Each);
                }
                else
                {
                    (int bar, long inBar) = meter.Place(chord.Key.Bar, (long)Math.Round(at * 1_000_000m, MidpointRounding.AwayFromZero));
                    note["bar"] = bar;
                    note["beat"] = inBar / 1_000_000m;
                }

                note["beats"] = Math.Round(step * gate / 100m, 3);
                note.Remove("tick");
                note.Remove("ticks");
                note.Remove(PitchBend.FromKey);   // a step is a note of its own: it bends by itself, whatever piece of a tied note it was made from
                note.Remove(PitchBend.ToKey);
                if (!join) note.Remove("tie");
                yield return note;
            }
        }
    }

    // strum: the notes that start together are spread over a short time (the rule is NotePipeline.StrumDelays, shared with the strum step)
    private static IEnumerable<JsonObject> Strum(RenderRequest r, IReadOnlyList<JsonObject> notes, Func<string, string> text)
    {
        long spread = Math.Clamp(Int(text("spread"), 120), 0, 4000) * 1000L;   // micro-beats
        string direction = text("direction");
        ulong? key = text("loose") == "on" ? r.Seed ^ 0x5354525553484C4FUL : null;
        static long Micro(decimal beats) => (long)Math.Round(beats * 1_000_000m, MidpointRounding.AwayFromZero);
        Meter meter = Meter.Of(r);
        long barMicro = Micro(meter.Each);   // the song's meter: a note delayed past the bar line moves into the next bar
        if (barMicro <= 0) barMicro = 4_000_000;
        int chordIndex = 0;
        // ties join (ample 2): a tied piece is no new chord, it stays with the note it continues (a delayed note keeps its end); restrike (an ample 1
        // block without the word, as 0.1.32) strums the pieces at the bar line again
        Dictionary<JsonObject, JsonObject> continued = KeepsTies(r) ? Continued(notes, Meter.Of(r)) : new(ReferenceEqualityComparer.Instance);
        // the piece that goes on from each note (the first one in the order of the notes when two would): a tied chain is one note for the strum
        Dictionary<JsonObject, JsonObject> next = new(ReferenceEqualityComparer.Instance);
        foreach (JsonObject n in notes)
        {
            if (continued.TryGetValue(n, out JsonObject? head)) next.TryAdd(head, n);
        }

        HashSet<JsonObject> dropped = new(ReferenceEqualityComparer.Instance);
        IEnumerable<IGrouping<(int Bar, long Beat), JsonObject>> chords = notes
            .Where(n => !continued.ContainsKey(n))
            .GroupBy(n => (Bar: n["bar"]?.GetValue<int>() ?? 1, Beat: Micro(Beat(n, "beat", 0))))
            .OrderBy(g => g.Key.Bar)
            .ThenBy(g => g.Key.Beat);
        foreach (IGrouping<(int Bar, long Beat), JsonObject> chord in chords)
        {
            JsonObject[] ranked = [.. chord.Select((n, i) => (n, i)).OrderBy(x => x.n["pitch"]?.GetValue<int>() ?? 60).ThenBy(x => x.i).Select(x => x.n)];
            bool lowFirst = direction == "down" || (direction == "alternate" && chordIndex % 2 == 0);
            long[] delays = NotePipeline.StrumDelays(ranked.Length, spread, lowFirst, key, $"c:{chord.Key.Bar}:{chord.Key.Beat}");
            for (int i = 0; i < ranked.Length; i++)
            {
                if (delays[i] == 0) continue;
                // ties join: a piece the delay passes completely is dropped, the piece it lands in is the attack (no longer a tie), so the note keeps its end
                JsonObject note = ranked[i];
                long delay = delays[i];
                while (next.TryGetValue(note, out JsonObject? piece) && delay >= Micro(Beat(note, "beats", 4)))
                {
                    delay -= Micro(Beat(note, "beats", 4));
                    dropped.Add(note);
                    note = piece;
                    note.Remove("tie");
                }

                int bar = note["bar"]?.GetValue<int>() ?? 1;
                long length = Micro(Beat(note, "beats", 1));
                long at = Micro(Beat(note, "beat", 0)) + delay;
                (int there, long inBar) = meter.Song is null ? (bar + (int)(at / barMicro), at % barMicro) : meter.Place(bar, at);
                if (there != bar) note["bar"] = there;
                note["beat"] = inBar / 1_000_000m;
                note["beats"] = Math.Max(1, length - delay) / 1_000_000m;
                note.Remove("tick");
                note.Remove("ticks");
            }

            if (ranked.Length > 1) chordIndex++;
        }

        return dropped.Count == 0 ? notes : [.. notes.Where(n => !dropped.Contains(n))];
    }

    // chord: every note becomes a chord on that root note
    private static IEnumerable<JsonObject> ChordNotes(RenderRequest r, IReadOnlyList<JsonObject> notes, Func<string, string> text)
    {
        int[] intervals = text("type") switch
        {
            "minor" => [0, 3, 7],
            "sus2" => [0, 2, 7],
            "sus4" => [0, 5, 7],
            "7" => [0, 4, 7, 10],
            "maj7" => [0, 4, 7, 11],
            "min7" => [0, 3, 7, 10],
            "dim" => [0, 3, 6],
            "power" => [0, 7, 12],
            _ => [0, 4, 7],
        };
        int inversion = Math.Clamp(Int(text("inversion"), 0), 0, intervals.Length - 1);
        foreach (JsonObject note in notes)
        {
            int root = note["pitch"]?.GetValue<int>() ?? 60;
            int[] pitches = [.. intervals.Select((interval, i) => root + interval + (i < inversion ? 12 : 0))];
            foreach (int pitch in pitches)
            {
                yield return Moved((JsonObject)note.DeepClone(), pitch);
            }
        }
    }
    //BLOCKS
}
