using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 5, the segment key of a block that sums several inputs (a mixer, a bus, a crossfade). Under-keying serves a stale segment, so every value that changes the
/// sound has to change the key; over-keying only costs hits, so a block that does not reach the mixer must not. The sound is the check: the planner's segments played
/// through <see cref="SegmentJobs"/> and <see cref="SegmentInput"/> are compared bit for bit with a fresh Build.
/// </summary>
public sealed class PulseMixerKeyTests(ITestOutputHelper output)
{
    private const int Bars = 12;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    // three instruments (one placed at bar 5), two effects, a mixer with every per-input value, two buses, a crossfade, and a mixer over the buses
    private static string Song(string chords = "Am F C G Am F C G", string echo = "  feedback 35 %\n", string bassAt = "5", string mix = "",
        string keysBus = "", string otherBus = "", string extra = "", string master = "", string gains = "-3 -6 0", string pan = "l r c", string busGain = "-2") => P.Header()
        + $"midi-clip chords at 1 for 8 {{\n  chords {chords}\n}}\n"
        + "midi-clip line at 5 for 8 {\n  chords Dm G C Am\n}\n"
        + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + $"bass low at {bassAt} for 8 {{\n  from line.notes -> notes\n}}\n"
        + "piano keys at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + $"delay echo {{\n  time 250 ms\n{echo}  from lead.audio -> audio\n}}\n"
        + "reverb room {\n  from low.audio -> audio\n}\n"
        + $"mixer mix {{\n  gains {gains}\n  pan {pan}\n{mix}  from echo.audio -> audio1\n  from room.audio -> audio2\n  from keys.audio -> audio3\n}}\n"
        + $"bus keysbus {{\n  gain {busGain}\n{keysBus}  from keys.audio -> audio1\n}}\n"
        + $"bus otherbus {{\n{otherBus}  from room.audio -> audio1\n}}\n"
        + "crossfade xf {\n  from echo.audio -> a\n  from keys.audio -> b\n}\n"
        + "mixer top {\n  from keysbus.audio -> audio1\n  from otherbus.audio -> audio2\n}\n"
        + extra
        + $"master master {{\n{master}  from mix.audio -> audio\n}}\n";

    private static async Task<(AmpleDocument Doc, Dictionary<string, byte[]> Notes)> Parsed(EngineRig rig, string song, Dictionary<string, byte[]>? notes = null)
    {
        AmpleDocument doc = EngineRig.Parse(song);
        if (notes is not null) return (doc, notes);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        return (doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords"), ["line"] = P.NotesOf(rig, report, "line") });
    }

    private static Planner Keys(AmpleDocument doc, Dictionary<string, byte[]> notes) =>
        new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger());

    private static string Key(Planner planner, string block, int bar = -1) =>
        bar < 0 ? planner.SegKey(block, 0, Bars * (long)P.Bar) : planner.SegKey(block, bar * (long)P.Bar, (bar + 1) * (long)P.Bar);

    private static void Await(Func<bool> done)
    {
        DateTime end = DateTime.UtcNow + Patience;
        while (!done())
        {
            Assert.True(DateTime.UtcNow < end, "timed out");
            Thread.Sleep(2);
        }
    }

    private static short[][] Play(SegmentJobs jobs, SegmentInput input, string block, long length)
    {
        input.Feed();
        SegmentTicket? first = jobs.Ensure(block, input, [block], SegmentClass.Interactive, 0);
        if (first is not null)
        {
            Assert.True(first.Wait(Patience), block + ": first window");
            Assert.True(first.End == SegmentJobEnd.Done, $"{block}: {first.End} {first.Error}");
        }

        short[] l = new short[length], r = new short[length];
        int got = 0;
        Await(() =>
        {
            got += input.Pull(l.AsSpan(got, (int)Math.Min(4096, length - got)), r.AsSpan(got, (int)Math.Min(4096, length - got)));
            jobs.Pump(block, input, [block], SegmentClass.Interactive, 0);
            return got == length;
        });
        return [l, r];
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Instruments_through_a_mixer_a_bus_and_a_crossfade_play_through_the_segment_path_as_Builds_take()
    {
        string song = Song(master: "  limiter -12 dB\n");
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords"), ["line"] = P.NotesOf(rig, report, "line") };
        SegmentStore store = new(1L << 29, P.Bar);
        foreach (string block in new[] { "mix", "keysbus", "xf", "top", "master" })
        {
            short[][] want = P.Take(rig, report, block);
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
            using SegmentScheduler scheduler = new(2);
            SegmentJobs jobs = new(scheduler, store, planner, (b, a, z) => planner.SegKey(b, a, z));
            long length = planner.Length(block);
            Assert.Equal(want[0].LongLength, length);
            short[][] heard = Play(jobs, new SegmentInput(store, (a, z) => jobs.KeyOf(block, a, z), length, windowBars: 4), block, length);
            Assert.Equal(0, P.Differ(heard, want, 0, length));
            output.WriteLine($"{block}: {length} frames, {planner.MadeSegments.Count} segments made, bit-exact");

            // the same store and a new planner: every segment of the block is found under the same key, nothing is made again, and the sound is still Build's
            Planner again = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
            using SegmentScheduler scheduler2 = new(2);
            SegmentJobs jobs2 = new(scheduler2, store, again, (b, a, z) => again.SegKey(b, a, z));
            short[][] second = Play(jobs2, new SegmentInput(store, (a, z) => jobs2.KeyOf(block, a, z), length, windowBars: 4), block, length);
            Assert.Equal(0, P.Differ(second, want, 0, length));
            Assert.Empty(again.MadeSegments);
        }
    }

    private static string Variant(string name) => name switch
    {
        "gain" => Song(gains: "-4 -6 0"),
        "pan" => Song(pan: "r r c"),
        "solo" => Song(mix: "  solos off on off\n"),
        "mute" => Song(mix: "  mutes off off on\n"),
        "mono" => Song(mix: "  channels mono\n"),
        "placement" => Song(bassAt: "3"),
        "busgain" => Song(busGain: "-5"),
        "bussolo" => Song(otherBus: "  solo on\n"),
        "echo" => Song(echo: "  feedback 50 %\n"),
        "chords" => Song(chords: "Em F C G Am F C G"),
        _ => throw new ArgumentException(name),
    };

    [Theory]
    [InlineData("gain", "mix")]
    [InlineData("pan", "mix")]
    [InlineData("solo", "mix")]
    [InlineData("mute", "mix")]
    [InlineData("mono", "mix")]
    [InlineData("placement", "mix")]
    [InlineData("busgain", "keysbus")]
    [InlineData("bussolo", "keysbus")]
    [InlineData("bussolo", "top")]
    [InlineData("echo", "mix")]
    [InlineData("echo", "xf")]
    [InlineData("chords", "keysbus")]
    [InlineData("gain", "master")]
    [InlineData("bussolo", "master")]
    [Trait("Speed", "Slow")]
    public async Task A_value_that_changes_what_a_summing_block_plays_changes_its_key(string change, string block)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument bd, Dictionary<string, byte[]> notes) = await Parsed(rig, Song());
        string baseKey = Key(Keys(bd, notes), block);
        (AmpleDocument vd, Dictionary<string, byte[]> vn) = await Parsed(rig, Variant(change), change == "chords" ? null : notes);
        string key = Key(Keys(vd, vn), block);
        // the master reads the mix: its variant is the mix's (the bus solo does not reach it: the master is fed by `mix`, not by a bus)
        if (block == "master" && change == "bussolo") Assert.Equal(baseKey, key);
        else Assert.NotEqual(baseKey, key);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_change_that_does_not_reach_a_block_leaves_its_key()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument bd, Dictionary<string, byte[]> notes) = await Parsed(rig, Song());
        Planner baseKeys = Keys(bd, notes);
        string[] blocks = ["mix", "keysbus", "xf", "top", "master"];
        string[] baseline = [.. blocks.Select(b => Key(baseKeys, b))];

        // a block that nothing reads, an effect on a side branch, the master's own limiter (not the mix) and a bus gain: each leaves every block it cannot reach
        (string Label, string Song, string[] Same)[] cases =
        [
            ("an unrelated synth and effect", Song(extra: "synth side at 1 for 8 {\n  from chords.notes -> notes\n}\nreverb tail {\n  from side.audio -> audio\n}\n"), blocks),
            ("the master's limiter", Song(master: "  limiter -9 dB\n"), ["mix", "keysbus", "xf", "top"]),
            ("the other bus's gain", Song(otherBus: "  gain -6\n"), ["mix", "keysbus", "xf"]),
            ("the keys bus's gain", Song(busGain: "-5"), ["mix", "xf"]),
            ("the mixer's own values", Song(mix: "  solos on off off\n"), ["keysbus", "xf", "top"]),
        ];
        foreach ((string label, string song, string[] same) in cases)
        {
            (AmpleDocument vd, Dictionary<string, byte[]> vn) = await Parsed(rig, song, notes);
            Planner variant = Keys(vd, vn);
            foreach (string block in same) Assert.True(baseline[Array.IndexOf(blocks, block)] == Key(variant, block), $"{label}: the key of {block} moved");
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_edit_in_one_bar_changes_only_the_bars_of_the_mixer_it_can_reach()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument bd, Dictionary<string, byte[]> notes) = await Parsed(rig, Song());
        (AmpleDocument vd, Dictionary<string, byte[]> vn) = await Parsed(rig, Song(chords: "Am F C G Am F C Em"));   // the last bar of the 8-bar clip
        Planner baseKeys = Keys(bd, notes), variant = Keys(vd, vn);
        int changed = 0, kept = 0;
        for (int bar = 0; bar < Bars; bar++)
        {
            if (Key(baseKeys, "mix", bar) == Key(variant, "mix", bar)) kept++;
            else changed++;
        }

        output.WriteLine($"{changed} bars of the mixer changed, {kept} kept their key");
        Assert.True(changed >= 1 && changed <= 5, $"{changed} bars changed");
        Assert.Equal(Key(baseKeys, "mix", 0), Key(variant, "mix", 0));
        Assert.NotEqual(Key(baseKeys, "mix", 7), Key(variant, "mix", 7));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_mixer_with_a_control_or_an_input_it_does_not_play_is_refused_in_the_key_as_in_the_range()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument bd, Dictionary<string, byte[]> notes) = await Parsed(rig, Song());
        Assert.NotEmpty(Key(Keys(bd, notes), "mix"));
        AmpleDocument doc = EngineRig.Parse(Song());
        BlockNode mixer = doc.Blocks.Single(b => b.Name == "mix");
        mixer.Froms[0] = mixer.Froms[0] with { Input = "side" };
        NotSupportedException e = Assert.Throws<NotSupportedException>(() => Key(Keys(doc, notes), "mix"));
        Assert.Contains("is not one of the mixer's sound inputs", e.Message, StringComparison.Ordinal);
    }
}
