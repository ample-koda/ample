using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>How long a tracker block is: its music in whole bars, the same in Build, the planner of Pulse and the block card (TEST-MATRIX-product.md, D).</summary>
[Trait("Category", "Engine")]
public sealed class TrackerDurationTests
{
    private static int Bars(string root, string song)
    {
        AmpleDocument doc = TrackerRig.Parse(song);
        return BuildEngine.EffectiveBars(doc.Blocks.Single(b => b.Name == "t"), doc, BuildFiles.Of(root, null), EngineRig.Spec);
    }

    [Theory]
    [Trait("Tracker", "D-01")]
    [InlineData("tiny", 1, 84_672)]
    [InlineData("two", 2, 169_344)]
    [InlineData("odd", 2, 89_964)]
    public async Task An_unplaced_module_has_the_bars_of_its_music(string name, int bars, long frames)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync(name);
        Assert.Equal(bars, Bars(rig.Root, TrackerRig.Song(name)));
        Assert.Equal(bars, rig.Rig.Engine.SongBars(TrackerRig.Parse(TrackerRig.Song(name))));
        Assert.Equal(frames, TrackerRig.Prepared(name, bars).Plan.LengthFrames);

        // the same from a text in the song
        Assert.Equal(bars, Bars(rig.Root, "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n" + TrackerSongs.Inline(name) + "}\nmaster m {\n  from t.audio -> audio\n}\n"));
    }

    [Fact]
    [Trait("Tracker", "D-02")]
    public async Task A_module_that_ends_inside_a_bar_is_silent_to_the_bar_line()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        float[] sound = await rig.SoundAsync(TrackerRig.Song("two", tempo: "120"));
        Assert.Equal(2 * 2 * 88_200, sound.Length);
        Assert.False(TrackerRig.Silent(sound.AsSpan(2 * 160_000, 2 * 9_344)));
        Assert.True(TrackerRig.Silent(sound.AsSpan(2 * 169_344)));
    }

    [Theory]
    [Trait("Tracker", "D-03")]
    [Trait("Tracker", "D-04")]
    [InlineData("two", "  tempo song\n", "140", 151_200, 2)]
    [InlineData("tiny", "  speed 50 %\n", "125", 169_344, 2)]
    public async Task The_tempo_and_the_speed_change_the_length(string name, string lines, string tempo, long frames, int bars)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync(name);
        string song = TrackerRig.Song(name, lines, tempo: tempo);
        Assert.Equal(bars, Bars(rig.Root, song));
        AmpleDocument doc = TrackerRig.Parse(song);
        BlockNode block = doc.Blocks.Single(b => b.Name == "t");
        IFileDurationPlanner planner = (IFileDurationPlanner)BuiltInRenderers.All.Single(r => r.BlockType == "tracker");
        BlockClock clock = TrackerSongs.ClockOf(long.Parse(tempo, System.Globalization.CultureInfo.InvariantCulture) * 1000, 4);
        Assert.Equal(frames, planner.PlannedFrames(block, EngineRig.Spec.Templates["tracker"], BuildFiles.Of(rig.Root, null), clock, CancellationToken.None));
    }

    [Fact]
    [Trait("Tracker", "D-05")]
    public async Task A_tail_lets_a_held_note_ring()
    {
        // the last notes of nna go up at the end of the song and run through their release and their fade
        using TrackerRig rig = await TrackerRig.CreateAsync("nna");
        string song = TrackerRig.Song("nna", "  tail 10 s\n");
        int music = (int)TrackerRig.Prepared("nna", 8).Plan.LengthFrames, all = (int)TrackerRig.Prepared("nna", 8, ("tail", "10 s")).Plan.LengthFrames;
        Assert.Equal(2 * 84_672, music);
        Assert.InRange(all, music + 10_000, music + 441_000);
        Assert.Equal((all + 84_671) / 84_672, Bars(rig.Root, song));
        float[] sound = await rig.SoundAsync(song);
        Assert.False(TrackerRig.Silent(sound.AsSpan(2 * music, 2 * 5_000)));
        Assert.True(TrackerRig.Silent(sound.AsSpan(2 * all)));

        // a loop that no key and no fade would ever end stops with the song (KP: what would sound for ever is cut); only its last tick may lie behind it
        Assert.InRange(TrackerRig.Prepared("tiny", 7, ("tail", "10 s")).Plan.LengthFrames, 84_672, 84_672 + (2 * 882));
    }

    [Fact]
    [Trait("Tracker", "D-06")]
    public async Task A_module_that_jumps_back_plays_once()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("jump");
        TrackerPrepared prepared = TrackerRig.Prepared("jump", 1);
        Assert.Equal(TrackerEnd.LoopsBack, prepared.Plan.End);
        int bars = Bars(rig.Root, TrackerRig.Song("jump"));
        Assert.Equal((int)((prepared.Plan.LengthFrames + TrackerSongs.Bar - 1) / TrackerSongs.Bar), bars);
        await rig.BuildAsync(TrackerRig.Song("jump"));
    }

    [Fact]
    [Trait("Tracker", "D-07")]
    public async Task The_planner_of_pulse_has_the_same_bars()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        AmpleDocument doc = TrackerRig.Parse(TrackerRig.Song("two"));
        SegmentPlanner planner = new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal), 2, 0) { ProjectRoot = rig.Root };
        Assert.Equal(2L * TrackerSongs.Bar, planner.Length("t"));

        // without the folder the length is the default of a block, never an exception
        SegmentPlanner blind = new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal), 8, 0) { ProjectRoot = string.Empty };
        Assert.Equal(8L * TrackerSongs.Bar, blind.Length("t"));
    }

    [Fact]
    [Trait("Tracker", "D-08")]
    public async Task What_stands_behind_a_module_is_as_long_as_the_module()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        AmpleDocument doc = TrackerRig.Parse(TrackerSongs.Song(
            "two", more: "send fx {\n  from t.audio -> audio1\n}\nvolume v {\n  from t.audio -> audio\n  gain -3 dB\n}\nmixer mix {\n  from fx.through -> audio1\n  from v.audio -> audio2\n}\n"
            + "master m {\n  from mix.audio -> audio\n}\n"));
        SegmentPlanner planner = new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal), 2, 0) { ProjectRoot = rig.Root };
        BuildReport report = await rig.Rig.Engine.BuildAsync(doc);
        Assert.Equal(2L * TrackerSongs.Bar, planner.Length("v"));
        Assert.Equal(2 * 2 * TrackerSongs.Bar, rig.Sound(report, block: "v").Length);
    }
}
