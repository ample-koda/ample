using System.Collections.Concurrent;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Quick in a song that keeps float takes everywhere (ample 3 and later): a block that can play live does, so its take is not built before the first sound. What was
/// built is counted in the takebank, never timed.
/// </summary>
public sealed class PulseQuickFloatTests(ITestOutputHelper output)
{
    private const int Bars = 4;

    private const string Lead = "midi-clip chords at 1 for 4 {\n  chords Am F C G\n}\npiano lead at 1 for 4 {\n  from chords.notes -> notes\n}\n"
        + "bass low at 1 for 4 {\n  from chords.notes -> notes\n}\n";

    // an effect of several kinds on two chains, a send read on two outputs, a mixer and a bus
    private const string Chains = Lead
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\n"
        + "chorus wide {\n  from echo.audio -> audio\n}\n"
        + "eq bright {\n  high 3\n  from low.audio -> audio\n}\n"
        + "reverb room {\n  from bright.audio -> audio\n}\n"
        + "mixer mix {\n  gains -3 -6\n  pan l r\n  from wide.audio -> audio1\n  from room.audio -> audio2\n}\n"
        + "volume down {\n  gain -3 dB\n  from mix.audio -> audio\n}\n";

    private static string Song(string head, string blocks, string last) =>
        $"composition \"quick\" {{ {head}  tempo 120  master-seed 7 }}\n{blocks}master master {{\n  from {last}.audio -> audio\n}}\n";

    private static async Task<PulseSession> OpenAsync(EngineRig rig, string song, PulseMode mode, ConcurrentQueue<string>? log = null, bool keep = false) =>
        await PulseSession.OpenAsync(rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(song), rig.ProjectRoot, PulseOptions.Default with { Mode = mode, Keep = keep }, line => log?.Enqueue(line));

    // the blocks with a take in the bank, without the notes: a dry run looks and renders nothing
    private static async Task<string[]> MadeAsync(EngineRig rig, string song)
    {
        BuildReport looked = await rig.Engine.BuildAsync(EngineRig.Parse(song), new BuildOptions("bake") { PlanOnly = true });
        Assert.Equal("cached", looked.Blocks.Single(b => b.Block == "chords").Status);   // the look itself worked: the notes were made in every mode
        return [.. looked.Blocks.Where(b => b.Status == "cached" && b.Block != "chords").Select(b => b.Block).Order(StringComparer.Ordinal)];
    }

    [Theory]
    [InlineData("ample 3")]
    [InlineData("ample 4")]
    public async Task No_sound_is_built_before_quick_plays_a_song_whose_blocks_all_play_live(string head)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = Song(head, Chains, "down");
        using PulseSession session = await OpenAsync(rig, song, PulseMode.Quick);
        Assert.Empty(await MadeAsync(rig, song));
    }

    [Theory]
    [InlineData(PulseMode.Exact, false)]
    [InlineData(PulseMode.Dynamic, false)]
    [InlineData(PulseMode.Quick, true)]
    public async Task Exact_dynamic_and_a_quick_that_keeps_its_frames_build_the_float_takes(PulseMode mode, bool keep)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = Song("ample 4", Chains, "down");
        using PulseSession session = await OpenAsync(rig, song, mode, keep: keep);
        Assert.Equal(["bright", "down", "echo", "lead", "low", "mix", "room", "wide"], await MadeAsync(rig, song));
    }

    [Theory]
    [InlineData("reverse turned {\n  from echo.audio -> audio\n}\n")]
    [InlineData("normalize turned {\n  peak -1\n  from echo.audio -> audio\n}\n")]
    [InlineData("denoise turned {\n  from echo.audio -> audio\n}\n")]
    [InlineData("vocoder turned {\n  from echo.audio -> carrier\n  from lead.audio -> modulator\n}\n")]
    [InlineData("follow level {\n  from lead.audio -> audio\n}\nvolume turned {\n  gain -14 dB * level.level\n  from echo.audio -> audio\n}\n")]
    [InlineData("pitch turned {\n  semitones 3\n  from echo.audio -> audio\n}\n")]
    [InlineData("splitter apart {\n  from echo.audio -> audio\n}\nmixer turned {\n  from apart.left -> audio1\n  from apart.right -> audio2\n}\n")]
    [InlineData("reverse turned {\n  takes 16\n  from echo.audio -> audio\n}\n")]
    public async Task A_block_that_cannot_play_live_keeps_its_take_and_what_comes_after_it_plays_live(string turned)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = Song("ample 4", Lead + "delay echo {\n  from lead.audio -> audio\n}\n" + turned
            + "reverb room {\n  from turned.audio -> audio\n}\nflanger low2 {\n  from low.audio -> audio\n}\n"
            + "mixer mix {\n  from room.audio -> audio1\n  from low2.audio -> audio2\n}\n", "mix");
        ConcurrentQueue<string> log = new();
        using PulseSession session = await OpenAsync(rig, song, PulseMode.Quick, log);
        string[] made = await MadeAsync(rig, song);
        output.WriteLine(string.Join("\n", log) + "\nmade: " + string.Join(", ", made));
        Assert.Contains("turned", made);
        Assert.Empty(made.Intersect(["room", "low", "low2", "mix"]));
    }

    [Fact]
    public async Task The_older_takes_float_keeps_its_takes_and_a_block_with_its_own_takes_16_plays_live()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string old = Song("ample 2  takes float", Chains, "down");
        using (PulseSession session = await OpenAsync(rig, old, PulseMode.Quick)) Assert.Contains("mix", await MadeAsync(rig, old));

        using EngineRig fresh = await EngineRig.CreateAsync();
        string own = Song("ample 4", Chains.Replace("reverb room {\n", "reverb room {\n  takes 16\n", StringComparison.Ordinal), "down");
        using PulseSession live = await OpenAsync(fresh, own, PulseMode.Quick);
        Assert.Empty(await MadeAsync(fresh, own));
    }

    [Fact]
    public async Task Quick_from_the_first_bar_is_the_float_take_of_Build_to_a_few_steps_and_the_takes_are_used_when_they_are_there()
    {
        string song = Song("ample 4", Chains, "down");
        int live = await LargestAsync(song, builtFirst: false);
        Assert.InRange(live, 0, 32);   // 60 dB under full scale: nothing is silent, shifted or cut
        Assert.Equal(0, await LargestAsync(song, builtFirst: true));   // the takes of the build are played: its samples
    }

    [Fact]
    public async Task A_take_over_full_scale_under_a_live_block_keeps_its_floats()
    {
        // the reverse plays its take and is over full scale; the volume after it plays live and brings it down
        string song = Song("ample 4", Lead + "volume loud {\n  gain 24 dB\n  from lead.audio -> audio\n}\n"
            + "reverse turned {\n  from loud.audio -> audio\n}\nvolume down {\n  gain -24 dB\n  from turned.audio -> audio\n}\n", "down");
        Assert.InRange(await LargestAsync(song, builtFirst: false), 0, 2);
    }

    [Theory]
    [InlineData("synth hot at 1 for 4 {\n  gain 24 dB\n  from chords.notes -> notes\n}\n")]
    [InlineData("piano hot at 1 for 4 {\n  gain 24 dB\n  from chords.notes -> notes\n}\n")]
    [InlineData("mda-epiano hot at 1 for 4 {\n  gain 24 dB\n  from chords.notes -> notes\n}\n")]
    public async Task An_instrument_over_full_scale_under_a_live_block_keeps_its_floats(string hot)
    {
        string song = Song("ample 4", Lead + hot + "volume down {\n  gain -24 dB\n  from hot.audio -> audio\n}\n", "down");
        Assert.InRange(await LargestAsync(song, builtFirst: false), 0, 2);
    }

    // Pins: one block of each kind alone between an instrument and the master, live in quick from the first bar, against the float take of Build
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("chorus x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("flanger x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("phaser x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("tremolo x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("width x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("filter x {\n  cutoff 900\n  from lead.audio -> audio\n}\n")]
    [InlineData("eq x {\n  low 4\n  high -3\n  from lead.audio -> audio\n}\n")]
    [InlineData("distortion x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("bitcrusher x {\n  bits 16\n  from lead.audio -> audio\n}\n")]
    [InlineData("limiter x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("gate x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("compressor x {\n  from lead.audio -> audio\n  from low.audio -> key\n}\n")]
    [InlineData("tape x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("pan x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("reverb x {\n  from lead.audio -> audio\n}\n")]
    [InlineData("pitch x {\n  semitones 3\n  from lead.audio -> audio\n}\n")]
    [InlineData("crossfade x {\n  from lead.audio -> a\n  from low.audio -> b\n}\n")]
    [InlineData("curve sweep {\n  value auto(1:0, 5:1000)\n}\nbus x {\n  gain -14 dB * sweep.level\n  from lead.audio -> audio1\n}\n")]
    [InlineData("volume x {\n  gain -12 dB * env.level\n  from low.audio -> audio\n}\nfollow env {\n  from lead.audio -> audio\n}\n")]
    [InlineData("send feed {\n  levels -6 -14\n  from lead.audio -> audio1\n}\nmixer x {\n  from feed.through -> audio1\n  from feed.send -> audio2\n}\n")]
    [InlineData("volume loud {\n  gain 24 dB\n  from lead.audio -> audio\n}\nvolume x {\n  gain -24 dB\n  from loud.audio -> audio\n}\n")]
    [InlineData("curve sweep {\n  value auto(1:0, 5:1000)\n}\nfilter x {\n  cutoff 2000 * sweep.level\n  from lead.audio -> audio\n}\n")]
    public async Task Every_kind_of_block_in_quick_is_Build_to_a_few_steps(string block) =>
        Assert.InRange(await LargestAsync(Song("ample 4", Lead + block, "x"), builtFirst: false), 0, 32);

    // Pins: a tracker read on its lanes, each lane its own sound: alone in a mixer, and with one lane under a block that keeps its take
    [Theory]
    [InlineData("volume x {\n  from t.lane1 -> audio\n}\n", true)]
    [InlineData("reverse x {\n  from t.lane1 -> audio\n}\n", false)]
    public async Task The_lanes_of_a_tracker_are_not_mixed_up(string x, bool live)
    {
        using TrackerRig built = await TrackerRig.CreateAsync("two"), fresh = await TrackerRig.CreateAsync("two");
        string song = TrackerSongs.Song("two", "  lanes lane1=1 lane2=2 lane3=3\n", more: x + "mixer mix {\n  from x.audio -> audio1\n  from t.lane2 -> audio2\n"
            + "  from t.lane3 -> audio3\n}\nmaster m {\n  from mix.audio -> audio\n}\n");
        Assert.InRange(await LargestAsync(built.Rig, fresh.Rig, song), 0, 32);
        BuildReport looked = await fresh.Rig.Engine.BuildAsync(EngineRig.Parse(song), new BuildOptions("bake") { PlanOnly = true });
        Assert.Equal(live ? "waiting" : "cached", looked.Blocks.Single(b => b.Block == "x").Status);
        Assert.Equal(live ? "stale" : "cached", looked.Blocks.Single(b => b.Block == "t").Status);
        Assert.NotEqual("cached", looked.Blocks.Single(b => b.Block == "mix").Status);
    }

    // quick against Build over two bars, by default from frame 0 (no lead is missing there): the largest difference on the scale of 16 bits
    private async Task<int> LargestAsync(string song, bool builtFirst, long place = 0)
    {
        using EngineRig built = await EngineRig.CreateAsync();
        using EngineRig fresh = await EngineRig.CreateAsync();
        return await LargestAsync(built, builtFirst ? built : fresh, song, place);
    }

    private async Task<int> LargestAsync(EngineRig built, EngineRig played, string song, long place = 0)
    {
        (float[] wantLeft, float[] wantRight, bool _, int _) = FloatTake.Decode(built.Master(await built.Engine.BuildAsync(EngineRig.Parse(song))));
        short[][] want = [[.. wantLeft.Select(v => FloatTake.Round(v))], [.. wantRight.Select(v => FloatTake.Round(v))]];
        ConcurrentQueue<string> log = new();
        using PulseSession session = await OpenAsync(played, song, PulseMode.Quick, log);
        session.Input.Seek(place);
        short[] left = new short[512], right = new short[512];
        int worst = 0, loudest = 0;
        long got = 0, end = Math.Min(2L * P.Bar, want[0].Length - place);
        while (got < end)
        {
            int n = 0;
            Assert.True(SpinWait.SpinUntil(() => (n = session.Input.Pull(left, right)) > 0, TimeSpan.FromSeconds(60)), session.Failure ?? $"no sound after {got} frames of {end}");
            n = (int)Math.Min(n, end - got);
            for (int i = 0; i < n; i++)
            {
                worst = Math.Max(worst, Math.Max(Math.Abs(left[i] - want[0][place + got + i]), Math.Abs(right[i] - want[1][place + got + i])));
                loudest = Math.Max(loudest, Math.Abs((int)want[0][place + got + i]));
            }

            got += n;
        }

        foreach (string line in log) output.WriteLine(line);
        output.WriteLine($"largest difference {worst} of 32768, loudest sample {loudest}");
        Assert.True(loudest > 1000);
        return worst;
    }
}
