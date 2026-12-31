using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>Notes from and to a tracker block (TEST-MATRIX-product.md, N): the corpus that the browser reads too, and songs with instruments on the notes outputs.</summary>
[Trait("Category", "Engine")]
public sealed class TrackerNoteTakeTests
{
    private const int Row = TrackerSongs.Row, Bar = TrackerSongs.Bar;

    private static readonly Lazy<JsonDocument> Corpus = new(() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "tracker-block", "note-take.json"))));

    /// <summary>The cents and the parameter of a note, where the row leaves them out.</summary>
    private static readonly string[] Unwritten = ["0", "0"];

    public static TheoryData<string> Names(string part) =>
        [.. Corpus.Value.RootElement.GetProperty(part).EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];

    private static JsonElement Case(string part, string name) =>
        Corpus.Value.RootElement.GetProperty(part).EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);

    private static BlockClock ClockOf(JsonElement c)
    {
        JsonElement k = c.GetProperty("clock");
        return new BlockClock(k.GetProperty("rate").GetInt32(), k.GetProperty("samplesPerBar").GetInt32(), k.GetProperty("beatsPerBar").GetDouble(), k.GetProperty("tempoMilli").GetInt64(), 4);
    }

    private static TrackerPlaces PlacesOf(JsonElement c, BlockClock clock)
    {
        BlockNode block = c.GetProperty("restart").GetBoolean() ? TrackerSongs.Block(("placements", "restart")) : TrackerSongs.Block();
        foreach (JsonElement p in c.GetProperty("parts").EnumerateArray()) block.Parts.Add(new Part(p[0].GetInt32(), p[1].GetInt32(), string.Empty));
        return TrackerPlaces.Of(block, clock, c.GetProperty("bars").GetInt32());
    }

    [Fact]
    [Trait("Tracker", "N-01")]
    [Trait("Tracker", "N-02")]
    [Trait("Tracker", "N-12")]
    public void Every_frame_is_a_whole_tick_or_the_nearest_one()
    {
        foreach (JsonElement g in Corpus.Value.RootElement.GetProperty("grids").EnumerateArray())
        {
            int bar = g.GetProperty("samplesPerBar").GetInt32();
            TrackerNoteTake.Grid grid = TrackerNoteTake.Grid.Of(bar, g.GetProperty("beatsPerBar").GetDouble());
            Assert.Equal(g.GetProperty("ppq").GetInt64(), grid.Ppq);
            foreach (JsonElement p in g.GetProperty("points").EnumerateArray()) Assert.Equal(p[1].GetInt64(), grid.Tick(p[0].GetInt64()));

            // back again every frame is the same frame, exact or rounded
            for (long frame = 0; frame < bar; frame += 97) Assert.Equal(frame, grid.Frame(grid.Tick(frame)));
        }
    }

    [Theory]
    [Trait("Tracker", "N-03")]
    [Trait("Tracker", "N-04")]
    [MemberData(nameof(Names), "encode")]
    public void The_notes_of_the_core_become_a_note_take(string name)
    {
        JsonElement c = Case("encode", name);
        BlockClock clock = ClockOf(c);
        List<TrackerNoteEvent> events = [.. c.GetProperty("events").EnumerateArray().Select(e => new TrackerNoteEvent(
            e.GetProperty("frame").GetInt64(), e.GetProperty("frames").GetInt64(), e.GetProperty("channel").GetInt32(), e.GetProperty("instrument").GetInt32(), e.GetProperty("pitch").GetInt32(),
            e.GetProperty("cents").GetInt32(), e.GetProperty("velocity").GetInt32(), e.GetProperty("pan").GetInt32(), e.GetProperty("tied").GetBoolean()))];
        TrackerRouting routing = TrackerRouting.Parse(TrackerSongs.Block(), null, []);
        byte[] take = TrackerNoteTake.Encode(TrackerNoteTake.Of(events, PlacesOf(c, clock)), clock, routing.MidiChannelOf);
        using JsonDocument got = JsonDocument.Parse(take);
        Assert.Equal(Flat(c.GetProperty("notes")), Flat(got.RootElement.GetProperty("notes")));
    }

    // one line per note, the numbers written one way
    private static string Flat(JsonElement notes) => string.Join('\n', notes.EnumerateArray().Select(n => string.Join(' ', n.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)
        .Select(p => p.Name + "=" + (p.Value.ValueKind == JsonValueKind.Number ? p.Value.GetDouble().ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            : p.Value.ValueKind == JsonValueKind.Object ? p.Value.GetProperty("pitch").GetString() : p.Value.ToString())))));

    [Theory]
    [Trait("Tracker", "N-06")]
    [Trait("Tracker", "N-07")]
    [MemberData(nameof(Names), "decode")]
    public void The_notes_of_the_song_become_notes_of_the_core(string name)
    {
        JsonElement c = Case("decode", name);
        BlockClock clock = ClockOf(c);
        List<(string, string)> lines = [("instrument", c.GetProperty("instrument").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)), ("play", "notes")];
        if (c.GetProperty("noteChannels").GetString() is { Length: > 0 } channels) lines.Add(("note-channels", channels));
        TrackerSettingsResult settings = TrackerSongs.Settings(TrackerSongs.Load("tiny"), TrackerSongs.Block([.. lines]), clock: clock);
        List<string> warnings = [];
        IEnumerable<TrackerOutsideNote> got = TrackerNoteTake.Decode(Encoding.UTF8.GetBytes(c.GetProperty("take").GetRawText()), settings, PlacesOf(c, clock), clock, TrackerFormat.It, warnings);
        Assert.Equal(
            string.Join('\n', c.GetProperty("notes").EnumerateArray().Select(n => string.Join(' ', n.EnumerateArray().Select(v => v.ToString()).Concat(Unwritten).Take(8)))),
            string.Join('\n', got.Select(n => FormattableString.Invariant($"{n.Frame} {n.Channel} {n.Cell.Note} {n.Cell.Instrument} {n.Cell.Volume} {n.Off} {n.Cents} {n.Cell.Param}"))));
        Assert.Equal(c.GetProperty("warnings").GetInt32(), warnings.Count);
        Assert.All(warnings, w => Assert.Contains("AMP7124", w, StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Tracker", "N-01")]
    [Trait("Tracker", "N-05")]
    public async Task An_instrument_of_the_song_plays_an_instrument_of_the_module()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        BuildReport report = await rig.BuildAsync(TrackerSongs.Song(
            "tiny",
            "  outside ins:3\n  note-lanes notes1=ins:3\n",
            more: "synth s {\n  from t.notes1 -> notes\n  attack 0 ms\n}\nmixer mix {\n  from t.audio -> audio1\n  from s.audio -> audio2\n}\nmaster m {\n  from mix.audio -> audio\n}\n"));
        // the player leaves instrument 3 (the tick on channel 3) out: it is the module without channel 3
        TrackerRig.Same(await rig.SoundAsync(TrackerRig.Song("tiny", "  mute 3\n")), rig.Sound(report));
        float[] synth = rig.Sound(report, block: "s");
        Assert.True(TrackerRig.Silent(synth.AsSpan(0, 2 * 8 * Row)));
        Assert.False(TrackerRig.Silent(synth.AsSpan(2 * 42_336, 2 * 200)));

        using JsonDocument notes = JsonDocument.Parse(rig.Bytes(report, "t", "notes1")!);
        JsonElement only = Assert.Single(notes.RootElement.GetProperty("notes").EnumerateArray());
        Assert.Equal(2 * 84_672, only.GetProperty("tick").GetInt64());
        Assert.Equal(2, only.GetProperty("channel").GetInt32());
    }

    [Fact]
    [Trait("Tracker", "N-06")]
    [Trait("Tracker", "N-08")]
    [Trait("Speed", "Slow")]
    public async Task A_clip_plays_the_instruments_of_the_module()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        string clip = "midi-clip c at 1 for 1 {\n  melody \"C5:1/4 D5:1/4 E5:1/4\"\n}\n" + "master m {\n  from t.audio -> audio\n}\n";
        const string Connect = "  from c.notes -> notes\n";
        float[] notes = await rig.SoundAsync(TrackerSongs.Song("tiny", Connect + "  play notes\n  instrument 1\n", "at 1 for 1", more: clip));
        float[] both = await rig.SoundAsync(TrackerSongs.Song("tiny", Connect + "  play both\n  instrument 1\n", "at 1 for 1", more: clip));
        float[] patterns = await rig.SoundAsync(TrackerSongs.Song("tiny", Connect + "  play patterns\n  instrument 1\n", "at 1 for 1", more: clip));
        // the pluck is 4,000 frames long: it sounds at each quarter and is over before the next
        foreach (int quarter in new[] { 0, 1, 2 }) Assert.False(TrackerRig.Silent(notes.AsSpan(2 * quarter * 4 * Row, 2 * 1_000)));
        Assert.True(TrackerRig.Silent(notes.AsSpan(2 * 12 * Row)));
        TrackerRig.Same(TrackerRig.Core("tiny", Bar - TrackerRun.CutFrames), patterns.AsSpan(0, 2 * (Bar - TrackerRun.CutFrames)));
        Assert.False(both.AsSpan().SequenceEqual(patterns));
        Assert.True(TrackerRig.Peak(both) >= TrackerRig.Peak(notes) / 2);
    }

    [Fact]
    [Trait("Tracker", "N-09")]
    [Trait("Tracker", "N-10")]
    [Trait("Speed", "Slow")]
    public async Task A_pitch_curve_bends_the_module_and_not_its_length()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        float[] bent = await rig.SoundAsync(TrackerRig.Song("tiny", "  pitch auto(1: 0, 2: 12)\n")), plain = await rig.SoundAsync(TrackerRig.Song("tiny"));
        Assert.Equal(plain.Length, bent.Length);
        // the first tick (882 frames at tempo 125) still has the pitch of the start
        TrackerRig.Same(plain.AsSpan(0, 2 * 882), bent.AsSpan(0, 2 * 882));
        Assert.False(plain.AsSpan(2 * Bar / 2, 2 * Row).SequenceEqual(bent.AsSpan(2 * Bar / 2, 2 * Row)));
    }

    [Fact]
    [Trait("Tracker", "N-11")]
    public async Task The_movements_of_the_module_are_controls_of_the_song()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        BuildReport report = await rig.BuildAsync(TrackerSongs.Song(
            "tiny",
            "  controls control1=row control2=beat control3=volume:1\n",
            more: "filter f {\n  from t.audio -> audio\n  type lowpass\n  cutoff 400 Hz + 4000 * t.control1\n}\n"
                + "filter g {\n  from f.audio -> audio\n  type lowpass\n  cutoff 900 Hz + 4000 * t.control3\n}\n"
            + "master m {\n  from g.audio -> audio\n}\n"));
        ControlCurve row = ControlCurve.Decode(rig.Bytes(report, "t", "control1")!);
        TrackerPlan plan = TrackerRig.Prepared("tiny", 1).Plan;
        IReadOnlyList<(long Frame, int Value)> steps = TrackerNotes.Controls(plan, new TrackerControlSource(TrackerControlKind.Row), CancellationToken.None);
        for (int i = 0; i < row.Values.Length; i++)
        {
            long frame = (long)i * 44_100 / ControlCurve.Rate;
            if (frame >= plan.LengthFrames) break;   // the point at the end of the block: a control is 0 where its block is over
            Assert.Equal(steps.LastOrDefault(s => s.Frame <= frame).Value, row.Values[i]);
        }
    }

    // the clip has no bar 2. Without a word the notes go on in the time of the block; a tracker that begins again reads them from their first bar at every placement.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("", "at 5 for 3, 9 for 3", "1 3")]
    [InlineData("  placements restart\n", "at 5 for 3, 9 for 3", "1 3 5 7")]
    [InlineData("  placements restart\n", "at 5 for 4", "1 3 4")]
    public async Task A_gap_of_the_clip_is_silent_in_a_tracker(string word, string place, string bars)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        const string Clip = "midi-clip c at 1 for 1, 3 for 2 {\n  notes 1:0:1:72:100 2:0:1:72:100 3:0:1:72:100 4:0:1:72:100\n}\nmaster m {\n  from t.audio -> audio\n}\n";
        float[] sound = await rig.SoundAsync(TrackerSongs.Song("tiny", "  from c.notes -> notes\n  play notes\n  instrument 1\n" + word, place, more: Clip));
        int bar = TrackerSongs.Bar;
        Assert.Equal(bars, string.Join(' ', Enumerable.Range(0, (sound.Length / 2 / bar)).Where(b => !TrackerRig.Silent(sound.AsSpan(2 * b * bar, 2 * 1_000))).Select(b => b + 1)));
    }
}
