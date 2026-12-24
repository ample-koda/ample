using System.Diagnostics;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 1b, the planner shapes that were refused so far: a mixer (several inputs summed as Build's mixer does), the fan-out of one block into several
/// consumers (made once per range), a sidechain (a compressor's key is another block, read at the same take frames as the sound it keys) and the combined
/// master (chains, a mixer and the master's limiter, with a block placed later). Every range is compared bit for bit with Build's take.
/// </summary>
public sealed partial class PulseSegmentPlannerTests
{
    private static Dictionary<string, byte[]> NotesOfClips(EngineRig rig, BuildReport report, AmpleDocument doc) =>
        doc.Blocks.Where(x => x.Type == "midi-clip").ToDictionary(x => x.Name, x => NotesOf(rig, report, x.Name), StringComparer.Ordinal);

    // the ranges of a song of `bars` bars whose placed block starts at bar `placed`: the start, the middle of a bar, the last bar, a range across the placed block's start
    private static (string Label, long A, long B)[] ShapeRanges(int bars, int placed) =>
    [
        ("bar 1", 0, Bar), ("mid-bar", (Bar * 2L) + 12345, (Bar * 3L) + 12345), ("last bar", Bar * (bars - 1L), Bar * bars),
        ("across the placed start", (Bar * (placed - 1L)) - 30001, (Bar * (placed - 1L)) + 30007), ("unaligned tail", (Bar * (bars - 3L)) + 777, Bar * bars),
    ];

    private async Task<int> CheckAgainstBuildAsync(string song, int bars, int placed, string[] blocks, Func<AmpleDocument, Dictionary<string, byte[]>, Planner>? make = null)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = NotesOfClips(rig, report, doc);
        int checkedRanges = 0;
        foreach (string block in blocks)
        {
            short[][] want = Take(rig, report, block);
            Assert.Equal(new Planner(EngineRig.Spec, doc, notes, bars, FromStart).Length(block), want[0].LongLength);   // the planner's length is Build's
            foreach ((string label, long a, long b) in ShapeRanges(bars, placed))
            {
                Planner planner = make?.Invoke(doc, notes) ?? new Planner(EngineRig.Spec, doc, notes, bars, FromStart);
                int differ = Differ(planner.Range(block, a, b), want, a, b);
                output.WriteLine($"{block} {label} [{a}, {b}): {differ} differ");
                Assert.Equal(0, differ);
                checkedRanges++;
            }
        }

        return checkedRanges;
    }

    // the key of these reads the bar's notes from the twin itself, which stands inside the bend, and inside the fold of a mono block
    [Theory]
    [InlineData("mda-epiano", "")]
    [InlineData("mda-epiano", "  channels mono\n")]
    [InlineData("mda-dx10", "")]
    [InlineData("opl", "")]
    public async Task An_instrument_that_tells_its_own_window_is_Build_for_any_range_when_its_notes_bend(string type, string body) =>
        Assert.True(await CheckAgainstBuildAsync(
            Header() + "midi-clip line at 1 for 8 {\n  notes \"1:0:3:60:100;bend=300 3:1:2:64:90 5:0:2:55:100;bend=-200 8:2:1:67:100;bend=100\"\n}\n"
            + $"{type} keys at 1 for 8 {{\n{body}  from line.notes -> notes\n}}\n",
            8, 5, ["keys"]) > 0);

    private static string MixerSong() => Header()
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G\n}\n"
        + "midi-clip line at 5 for 8 {\n  chords Dm G C Am\n}\n"
        + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "bass low at 5 for 8 {\n  from line.notes -> notes\n}\n"
        + "piano keys at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\n"
        + "reverb room {\n  from low.audio -> audio\n}\n"
        + "mixer mix {\n  gains -3 -6 0\n  pan l r c\n  from echo.audio -> audio1\n  from room.audio -> audio2\n  from keys.audio -> audio3\n}\n"
        + "mixer mix2 {\n  gains 0 -12\n  solos on off\n  from echo.audio -> audio1\n  from room.audio -> audio2\n}\n"
        + "mixer plain {\n  from keys.audio -> audio1\n  from room.audio -> audio2\n}\n";

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_mixer_is_the_sum_of_its_inputs_as_Build_makes_it_for_any_range()
    {
        int n = await CheckAgainstBuildAsync(MixerSong(), 12, 5, ["mix", "mix2", "plain"]);
        Assert.Equal(15, n);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Blocks_after_a_mixer_read_it_like_any_input()
    {
        string song = MixerSong() + "eq tone {\n  low 3\n  from mix.audio -> audio\n}\n" + "master master {\n  limiter -12 dB\n  from tone.audio -> audio\n}\n";
        Assert.Equal(10, await CheckAgainstBuildAsync(song, 12, 5, ["tone", "master"]));
    }

    [Fact]
    public async Task A_shape_the_planner_cannot_make_exactly_is_refused_with_a_reason()
    {
        string head = "midi-clip chords at 1 for 4 {\n  chords Am F\n}\nsynth lead at 1 for 4 {\n  from chords.notes -> notes\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        (string Block, string Extra, string Reason)[] cases =
        [
            // no template parameter of these blocks is automatable, so no song can carry a control on them yet; the guard is for the day one can
            ("b", "bus b {\n  from lead.audio -> audio1\n}\n", "no control on a mixer"),
            ("x", "synth other at 1 for 4 {\n  from chords.notes -> notes\n}\ncrossfade x {\n  from lead.audio -> a\n  from other.audio -> b\n}\n", "no control on a crossfade"),
            ("e", "synth other at 1 for 4 {\n  from chords.notes -> notes\n}\ndelay e {\n  from lead.audio -> audio\n  from other.audio -> audio\n}\n", "audio inputs"),
        ];
        foreach ((string block, string extra, string reason) in cases)
        {
            AmpleDocument doc = EngineRig.Parse(Header() + head + extra);
            if (reason.Contains("control", StringComparison.Ordinal)) doc.Blocks.Single(x => x.Name == block).ControlRefs.Add(new ControlRef("lead", "level", "gain", 1));
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = [] };
            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => new Planner(EngineRig.Spec, doc, notes, 4, FromStart).Range(block, 0, Bar));
            Assert.Contains(reason, refused.Message, StringComparison.Ordinal);
            output.WriteLine("refused: " + refused.Message);
        }
    }

    private static string BusSong(string busAParams, string busBParams, string mixParams = "") => Header()
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G\n}\n"
        + "midi-clip line at 5 for 8 {\n  chords Dm G C Am\n}\n"
        + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "bass low at 5 for 8 {\n  from line.notes -> notes\n}\n"
        + "piano keys at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\n"
        + "bus drumsbus {\n" + busAParams + "  from echo.audio -> audio1\n  from low.audio -> audio2\n}\n"
        + "bus keysbus {\n" + busBParams + "  from keys.audio -> audio1\n}\n"
        + "mixer mix {\n" + mixParams + "  from drumsbus.audio -> audio1\n  from keysbus.audio -> audio2\n}\n";

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_bus_is_a_mixer_with_a_gain_and_a_mute_after_the_sum_for_any_range()
    {
        string song = BusSong("  gains -3 -6\n  gain -4.5\n  mutes off on\n  pan l r\n", "  gain 2\n");
        Assert.Equal(15, await CheckAgainstBuildAsync(song, 12, 5, ["drumsbus", "keysbus", "mix"]));
        // a muted bus is silent, and the mix after it still is the build's
        string muted = BusSong("  mute on\n", "  gain -12\n  solos on\n");
        Assert.Equal(15, await CheckAgainstBuildAsync(muted, 12, 5, ["drumsbus", "keysbus", "mix"]));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_fixed_fader_on_a_bus_and_a_mixer_is_Build_for_any_range()
    {
        string song = BusSong("  gain -4.5\n  fader 42.19 %\n  fader-curve nectar\n", "  fader 60 %\n", "  fader 80\n");
        Assert.Equal(15, await CheckAgainstBuildAsync(song, 12, 5, ["drumsbus", "keysbus", "mix"]));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_moving_fader_on_a_bus_and_a_mixer_is_Build_for_any_range()
    {
        // a curve with the nectar law on a bus with a gain, a straight line on the other bus, an lfo on the mixer after both
        string song = BusSong("  gain -4.5\n  fader auto(1:100, 3:20, 6.5:75, 9:0)\n  fader-curve nectar\n", "  fader auto(2:10, 8:100)\n",
            "  fader lfo(2, 20, 100)\n");
        Assert.Equal(15, await CheckAgainstBuildAsync(song, 12, 5, ["drumsbus", "keysbus", "mix"]));
    }

    [Fact]
    public async Task A_gain_of_a_bus_that_moves_is_Build_for_any_range_also_with_a_fader()
    {
        string song = BusSong("  gain auto(1:-12, 3:0, 7:-60)\n  fader 42.19 %\n  fader-curve nectar\n", "  gain fadein(1, 6)\n  fader auto(2:10, 8:100)\n", "  fader 80\n");
        Assert.Equal(15, await CheckAgainstBuildAsync(song, 12, 5, ["drumsbus", "keysbus", "mix"]));
    }

    [Fact]
    public async Task A_level_and_a_pan_of_one_input_that_move_are_Build_for_any_range()
    {
        // a level on one bus, a pan on the other, both on one input of the mixer after them
        string song = BusSong("  gain1 auto(1:0, 3:-12.5, 6.5:-3, 9:-60)\n", "  pan1 auto(2:-32, 8:32)\n", "  gain1 lfo(2, -18, 0)\n  pan1 auto(1:20 s, 7:-7.5)\n");
        Assert.Equal(15, await CheckAgainstBuildAsync(song, 12, 5, ["drumsbus", "keysbus", "mix"]));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_solo_of_a_bus_elsewhere_in_the_song_mutes_the_other_buses_as_Build_does()
    {
        string song = BusSong("  gain -2\n", "  gain 0\n  solo on\n");
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = NotesOfClips(rig, report, doc);
        short[][] drums = Take(rig, report, "drumsbus");
        Assert.All(drums[0], v => Assert.Equal(0, v));   // the bus that is not soloed is silent in Build
        Assert.Equal(15, await CheckAgainstBuildAsync(song, 12, 5, ["drumsbus", "keysbus", "mix"]));
        // without the solo the same bus is heard, so the rule is what the test sees
        short[][] alone = Take(rig, await rig.Engine.BuildAsync(EngineRig.Parse(song.Replace("  solo on\n", string.Empty, StringComparison.Ordinal))), "drumsbus");
        Assert.Contains(alone[0], v => v != 0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_mixer_with_channels_mono_is_the_mean_of_its_two_sides_for_any_range()
    {
        string song = MixerSong() + "mixer mono {\n  channels mono\n  gains -3 -6\n  pan l r\n  from echo.audio -> audio1\n  from room.audio -> audio2\n}\n"
            + "bus monobus {\n  channels mono\n  gain -3\n  pan l\n  from keys.audio -> audio1\n}\n";
        Assert.Equal(10, await CheckAgainstBuildAsync(song, 12, 5, ["mono", "monobus"]));
    }

    private static string CrossfadeSong(string extra = "", string inputs = "  from echo.audio -> a\n  from room.audio -> b\n") => Header()
        + "midi-clip chords at 1 for 4 {\n  chords Am F C G\n}\n"
        + "midi-clip line at 1 for 8 {\n  chords Dm G C Am\n}\n"
        + "synth lead at 1 for 4 {\n  from chords.notes -> notes\n}\n"
        + "bass low at 1 for 8 {\n  from line.notes -> notes\n}\n"
        + "delay echo {\n  time 250 ms\n  from lead.audio -> audio\n}\n"
        + "reverb room {\n  from low.audio -> audio\n}\n"
        + "crossfade xf {\n  start 3\n  length 4\n" + extra + inputs + "}\n";

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_crossfade_is_exact_for_any_range_also_across_the_fade_with_a_shorter_input_and_a_missing_one()
    {
        // a is 4 bars and b 8: the take is 8 bars (a crossfade is no timeline block: bars, else 8) and a is silence after bar 4
        Assert.Equal(5, await CheckAgainstBuildAsync(CrossfadeSong(), 8, 4, ["xf"]));
        Assert.Equal(5, await CheckAgainstBuildAsync(CrossfadeSong("  shape exp\n"), 8, 4, ["xf"]));
        Assert.Equal(5, await CheckAgainstBuildAsync(CrossfadeSong("  start 2s\n  length 3s\n"), 8, 4, ["xf"]));
        Assert.Equal(5, await CheckAgainstBuildAsync(CrossfadeSong(inputs: "  from echo.audio -> a\n"), 8, 4, ["xf"]));
        // bars 12 makes the take longer than both inputs: silence at the end, the fade still on the absolute frames
        Assert.Equal(5, await CheckAgainstBuildAsync(CrossfadeSong("  bars 12\n"), 12, 4, ["xf"]));
        // a crossfade read by a master
        string song = CrossfadeSong() + "master master {\n  from xf.audio -> audio\n}\n";
        Assert.Equal(10, await CheckAgainstBuildAsync(song, 8, 4, ["xf", "master"]));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_mixer_bus_or_crossfade_with_a_placement_is_exact_including_its_length()
    {
        // Build's mixer ignores its own placement (it is a timeline block: the take is the song), the placed crossfade is as long as its placement or its inputs
        string mixers = MixerSong().Replace("mixer mix {", "mixer mix at 3 for 4 {", StringComparison.Ordinal)
            + "bus placedbus at 2 for 20 {\n  gain -4\n  from keys.audio -> audio1\n  from room.audio -> audio2\n}\n";
        Assert.Equal(15, await CheckAgainstBuildAsync(mixers, 21, 5, ["mix", "mix2", "placedbus"]));   // bar 2 + 20 bars: the placement makes the song 21 bars
        // a crossfade placed at the bar where its inputs start is exact; placed at another bar Build moves its inputs (BuildEngine.InputShift) and the planner refuses
        // that shape on purpose (SegmentPlanner.EffectShift: "built, not live"), so the placement at another bar is checked for the refusal and for Build's length
        string crossfade = CrossfadeSong("  bars 3\n").Replace("crossfade xf {", "crossfade xf at 1 for 3 {", StringComparison.Ordinal)
            + "master master {\n  from xf.audio -> audio\n}\n";
        Assert.Equal(10, await CheckAgainstBuildAsync(crossfade, 8, 1, ["xf", "master"]));
        string longer = CrossfadeSong().Replace("crossfade xf {", "crossfade xf at 3 for 10 {", StringComparison.Ordinal);
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(longer));
        Assert.Equal(10L * Bar, Take(rig, report, "xf")[0].LongLength);   // the placement sets the length
        NotSupportedException refused = await Assert.ThrowsAsync<NotSupportedException>(() => CheckAgainstBuildAsync(longer, 12, 4, ["xf"]));
        Assert.Contains("starts at another bar is built, not live", refused.Message, StringComparison.Ordinal);
        string atInputs = CrossfadeSong().Replace("crossfade xf {", "crossfade xf at 1 for 10 {", StringComparison.Ordinal);
        Assert.Equal(5, await CheckAgainstBuildAsync(atInputs, 12, 1, ["xf"]));   // the same length over the inputs' own bar is exact
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_placed_input_of_a_placed_mixer_is_placed_by_Builds_rule()
    {
        // a clip that starts at bar 5 feeds a mixer that is itself placed: the input's start is Build's PlacedAt, the mixer's placement changes nothing
        string song = MixerSong().Replace("mixer plain {", "mixer plain at 6 for 2 {", StringComparison.Ordinal)
            + "master master {\n  limiter -12 dB\n  from plain.audio -> audio\n}\n";
        Assert.Equal(10, await CheckAgainstBuildAsync(song, 12, 5, ["plain", "master"]));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task One_block_feeding_two_chains_is_made_once_per_range_and_both_consumers_are_exact()
    {
        string song = Header()
            + "midi-clip chords at 1 for 4 {\n  chords Am F C G\n}\n"
            + "synth lead at 1 for 4 {\n  from chords.notes -> notes\n}\n"
            + "delay echo {\n  time 250 ms\n  from lead.audio -> audio\n}\n"
            + "filter dark {\n  from lead.audio -> audio\n}\n"
            + "mixer mix {\n  gains -3 -3\n  from echo.audio -> audio1\n  from dark.audio -> audio2\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = NotesOfClips(rig, report, doc);
        foreach ((string label, long a, long b) in ShapeRanges(4, 2))
        {
            Planner planner = new(EngineRig.Spec, doc, notes, 4, FromStart);
            short[][] got = planner.Range("mix", a, b);
            Assert.Equal(0, Differ(got, Take(rig, report, "mix"), a, b));
            Assert.Equal(1, planner.Computed["lead"]);   // two consumers asked for the same frames of the instrument, it was made once
            Assert.Equal(1, planner.Computed["echo"]);
            output.WriteLine($"fan-out {label}: lead made {planner.Computed["lead"]} time(s), {planner.InstrumentFrames} instrument frames");
            foreach (string consumer in new[] { "echo", "dark" })
            {
                Assert.Equal(0, Differ(new Planner(EngineRig.Spec, doc, notes, 4, FromStart).Range(consumer, a, b), Take(rig, report, consumer), a, b));
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_sidechain_key_is_read_at_the_frames_of_the_sound_it_keys_also_behind_a_look_ahead_and_with_checkpoints()
    {
        const int Bars = 8;
        string song = Header()
            + "midi-clip chords at 1 for 8 {\n  chords Am F C G\n}\n"
            + "midi-clip beat at 1 for 8 {\n  chords Dm G C Am\n}\n"
            + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
            + "bass low at 1 for 8 {\n  from beat.notes -> notes\n}\n"
            + "limiter lim {\n  from lead.audio -> audio\n}\n"
            + "limiter klim {\n  from low.audio -> audio\n}\n"
            + "compressor duck {\n  threshold -30\n  ratio 4\n  from lim.audio -> audio\n  from klim.audio -> key\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = NotesOfClips(rig, report, doc);
        short[][] want = Take(rig, report, "duck");
        Assert.True(StreamingEffects.Create("limiter", _ => string.Empty, Rate, 2)!.LatencyFrames > 0, "the limiter before the compressor has a look-ahead");
        (string Label, long A, long B)[] ranges = [.. ShapeRanges(Bars, 4), ("bar 5", Bar * 4L, Bar * 5L)];
        foreach ((string label, long a, long b) in ranges)
        {
            int differ = Differ(new Planner(EngineRig.Spec, doc, notes, Bars, FromStart).Range("duck", a, b), want, a, b);
            output.WriteLine($"sidechain {label} [{a}, {b}): {differ} differ");
            Assert.Equal(0, differ);
        }

        // the key really matters: the same compressor without its key makes other samples
        string unkeyed = song.Replace("  from klim.audio -> key\n", string.Empty, StringComparison.Ordinal);
        BuildReport plainReport = await rig.Engine.BuildAsync(EngineRig.Parse(unkeyed));
        Assert.NotEqual(Take(rig, plainReport, "duck")[0], want[0]);

        // checkpoints of a keyed compressor: its state (the key's low pass, the envelope) goes on exactly from the saved frame
        Checkpoints store = new();
        Planner maker = new(EngineRig.Spec, doc, notes, Bars, FromStart);
        foreach (string instrument in new[] { "lead", "low" }) maker.MakeCheckpoints(instrument, store);
        foreach (string effect in new[] { "lim", "klim", "duck" }) maker.MakeEffectCheckpoints(effect, store);
        foreach ((string label, long a, long b) in ranges)
        {
            Planner seeker = new(EngineRig.Spec, doc, notes, Bars, FromStart, Start.Checkpoint, store);
            int differ = Differ(seeker.Range("duck", a, b), want, a, b);
            output.WriteLine($"sidechain with checkpoints {label}: {differ} differ, {seeker.EffectsRestored} effects restored");
            Assert.Equal(0, differ);
            if (a >= Bar) Assert.True(seeker.EffectsRestored > 0);
        }
    }

    private static string KeySong(string keyClip, string keyParams = "") => Header()
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G\n}\n"
        + "midi-clip beat at 1 for " + keyClip + " {\n  chords Dm G C Am\n}\n"
        + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "bass low at 1 for " + keyClip + " {\n  from beat.notes -> notes\n}\n"
        + "limiter lim {\n  from lead.audio -> audio\n}\n"
        + "compressor duck {\n  threshold -30\n  ratio 4\n" + keyParams + "  from lim.audio -> audio\n  from low.audio -> key\n}\n";

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_key_longer_or_shorter_than_the_sound_is_cut_or_silent_as_Build_reads_it()
    {
        const int Bars = 8;
        foreach ((string keyBars, string filter) in new[] { ("4", ""), ("8", ""), ("4", "  keyFilter 500\n"), ("2", "  keyFilter 500\n") })
        {
            string song = KeySong(keyBars, filter);
            using EngineRig rig = await EngineRig.CreateAsync();
            AmpleDocument doc = EngineRig.Parse(song);
            BuildReport report = await rig.Engine.BuildAsync(doc);
            Dictionary<string, byte[]> notes = NotesOfClips(rig, report, doc);
            short[][] want = Take(rig, report, "duck");
            foreach ((string label, long a, long b) in ShapeRanges(Bars, 4))
            {
                int differ = Differ(new Planner(EngineRig.Spec, doc, notes, Bars, FromStart).Range("duck", a, b), want, a, b);
                output.WriteLine($"key {keyBars} bars{filter.Trim()}, {label}: {differ} differ");
                Assert.Equal(0, differ);
            }

            // the render-once pass (with its length) and the seeks from its captured checkpoints, across the key's end
            foreach (bool capture in new[] { false, true })
            {
                Checkpoints store = new();
                Planner maker = new(EngineRig.Spec, doc, notes, Bars, FromStart);
                foreach (string instrument in new[] { "lead", "low" }) maker.MakeCheckpoints(instrument, store);
                maker.MakeEffectCheckpoints("lim", store);
                short[][] got = new Planner(EngineRig.Spec, doc, notes, Bars, FromStart).RenderChain("duck", store, _ => Bar, capture);
                Assert.Equal(0, Differ(got, want, 0, got[0].Length));
                Assert.Equal(want[0].LongLength, got[0].LongLength);
                if (!capture) continue;
                foreach ((string label, long a, long b) in ShapeRanges(Bars, 4))
                {
                    Planner seeker = new(EngineRig.Spec, doc, notes, Bars, FromStart, Start.Checkpoint, store);
                    Assert.Equal(0, Differ(seeker.Range("duck", a, b), want, a, b));
                }
            }
        }

        // a key of 12 bars on a sound of 8: the 4 bars of the key past the sound's end are not read (the sound ends, a look-ahead would see them)
        string longKey = KeySong("12").Replace("midi-clip chords at 1 for 8", "midi-clip chords at 1 for 12", StringComparison.Ordinal);
        using EngineRig longRig = await EngineRig.CreateAsync();
        AmpleDocument longDoc = EngineRig.Parse(longKey.Replace("synth lead at 1 for 8", "synth lead at 1 for 8", StringComparison.Ordinal));
        BuildReport longReport = await longRig.Engine.BuildAsync(longDoc);
        Dictionary<string, byte[]> longNotes = NotesOfClips(longRig, longReport, longDoc);
        short[][] longWant = Take(longRig, longReport, "duck");
        foreach ((string label, long a, long b) in ShapeRanges(Bars, 4))
        {
            Assert.Equal(0, Differ(new Planner(EngineRig.Spec, longDoc, longNotes, 12, FromStart).Range("duck", a, b), longWant, a, b));
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_keyed_effect_behind_a_look_ahead_is_exact_in_the_render_once_pass_with_and_without_checkpoints()
    {
        const int Bars = 8;
        string song = KeySong("8").Replace("limiter lim {", "limiter klim {\n  from low.audio -> audio\n}\nlimiter lim {", StringComparison.Ordinal)
            .Replace("from low.audio -> key", "from klim.audio -> key", StringComparison.Ordinal);
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = NotesOfClips(rig, report, doc);
        short[][] want = Take(rig, report, "duck");
        Assert.True(StreamingEffects.Create("limiter", _ => string.Empty, Rate, 2)!.LatencyFrames > 0, "the limiter before the compressor has a look-ahead");
        foreach (bool capture in new[] { false, true })
        {
            Checkpoints store = new();
            Planner maker = new(EngineRig.Spec, doc, notes, Bars, FromStart);
            maker.MakeCheckpoints("lead", store);
            maker.MakeCheckpoints("low", store);
            maker.MakeEffectCheckpoints("klim", store);
            short[][] got = new Planner(EngineRig.Spec, doc, notes, Bars, FromStart).RenderChain("duck", store, _ => Bar, capture);
            Assert.Equal(0, Differ(got, want, 0, got[0].Length));   // the pass makes Build's take, the key read at the sound's own frames
            Assert.Equal(want[0].LongLength, got[0].LongLength);
            output.WriteLine($"render once with capture={capture}: {store.Count} checkpoints");
            if (!capture) continue;
            foreach ((string label, long a, long b) in ShapeRanges(Bars, 4))
            {
                Planner seeker = new(EngineRig.Spec, doc, notes, Bars, FromStart, Start.Checkpoint, store);
                int differ = Differ(seeker.Range("duck", a, b), want, a, b);
                output.WriteLine($"seek from the captured checkpoints {label}: {differ} differ, {seeker.EffectsRestored} restored");
                Assert.Equal(0, differ);
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Chains_a_mixer_and_the_master_with_a_placed_block_are_exact_and_cost_one_bar_with_checkpoints()
    {
        const int Bars = 32;
        string song = Header()
            + "midi-clip chords at 1 for 32 {\n  chords Am F C G\n}\n"
            + "midi-clip line at 9 for 24 {\n  chords Dm G C Am\n}\n"
            + "synth lead at 1 for 32 {\n  from chords.notes -> notes\n}\n"
            + "bass low at 9 for 24 {\n  from line.notes -> notes\n}\n"
            + "piano keys at 1 for 32 {\n  from chords.notes -> notes\n}\n"
            + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\n"
            + "reverb room {\n  from echo.audio -> audio\n}\n"
            + "filter dark {\n  from low.audio -> audio\n}\n"
            + "chorus wide {\n  from keys.audio -> audio\n}\n"
            + "mixer mix {\n  gains -3 -6 0\n  pan l r c\n  from room.audio -> audio1\n  from dark.audio -> audio2\n  from wide.audio -> audio3\n}\n"
            + "master master {\n  limiter -12 dB\n  from mix.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = NotesOfClips(rig, report, doc);
        short[][] master = Take(rig, report, "master"), mix = Take(rig, report, "mix");
        Checkpoints store = new();
        Planner maker = new(EngineRig.Spec, doc, notes, Bars, FromStart);
        foreach (string instrument in new[] { "lead", "low", "keys" }) maker.MakeCheckpoints(instrument, store);
        foreach (string effect in new[] { "echo", "room", "dark", "wide", "master" }) maker.MakeEffectCheckpoints(effect, store);
        foreach ((string label, long a, long b) in ShapeRanges(Bars, 9))
        {
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, FromStart, Start.Checkpoint, store);
            int differ = Differ(planner.Range("master", a, b), master, a, b) + Differ(new Planner(EngineRig.Spec, doc, notes, Bars, FromStart).Range("mix", a, b), mix, a, b);
            output.WriteLine($"master + mix {label} [{a}, {b}): {differ} differ");
            Assert.Equal(0, differ);
        }

        // the limiter acts: the master is not the mix
        Assert.NotEqual(mix[0], master[0]);
        long barA = Bar * 20L, barB = Bar * 21L;
        foreach ((string label, Func<Planner> make) in new (string, Func<Planner>)[]
        {
            ("from the start", () => new Planner(EngineRig.Spec, doc, notes, Bars, FromStart)),
            ("instrument and effect checkpoints", () => new Planner(EngineRig.Spec, doc, notes, Bars, FromStart, Start.Checkpoint, store)),
        })
        {
            Planner planner = make();
            Stopwatch clock = Stopwatch.StartNew();
            short[][] got = planner.Range("master", barA, barB);
            clock.Stop();
            int differ = Differ(got, master, barA, barB);
            output.WriteLine($"one bar at bar 21 of {Bars}, {label}: {clock.Elapsed.TotalMilliseconds:0} ms, {planner.InstrumentFrames} instrument + {planner.EffectFrames} effect frames "
                + $"({planner.Restored} instruments, {planner.EffectsRestored} effects restored), {differ} differ");
            Assert.Equal(0, differ);
        }
    }
}
