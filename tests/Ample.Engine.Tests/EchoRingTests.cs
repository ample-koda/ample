using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// An echo without a placement rings out after a short sound from ample 4 on (<see cref="EchoRing"/>), in the build and in exact live play; ample 3 cut it off at the last bar of its input and an
/// old song keeps that. What the release of ample 3 played is in the old-song corpus (<c>echo-ring-a3</c>).
/// </summary>
[Trait("Category", "Engine")]
public sealed class EchoRingTests
{
    private const string Delay = "delay fx {\n  time 300 ms\n  feedback 60 %\n  from lead.audio -> audio\n}\n";
    private const string Reverb = "reverb fx {\n  size 60 %\n  decay 70 %\n  from lead.audio -> audio\n}\n";
    private const string Volume = "volume after {\n  gain -2 dB\n  from fx.audio -> audio\n}\n";

    // a clip of one bar, and a last note in bar eight so the song goes on
    private static string Song(string blocks, string last = "after", int ample = 4, string places = "at 1 for 1", string takes = "  takes 16") =>
        $"composition \"ring\" {{ ample {ample}{takes}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip hit {places} {{\n  notes 1:0:3.5:60:110\n}}\nmidi-clip end at 8 for 1 {{\n  notes 1:0:1:48:90\n}}\n"
        + "synth lead {\n  gain -12 dB\n  from hit.notes -> notes\n}\nsynth low {\n  gain -12 dB\n  from end.notes -> notes\n}\n"
        + blocks
        + $"mixer sum {{\n  from {last}.audio -> audio1\n  from low.audio -> audio2\n}}\nmaster out {{\n  tail off\n  from sum.audio -> audio\n}}\n";

    private static async Task<(EngineRig Rig, BuildReport Built, AmpleDocument Doc)> BuildAsync(string song)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return (rig, await rig.Engine.BuildAsync(doc), doc);
    }

    private static int Bars(string song, string block)
    {
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(song));
        return BuildEngine.EffectiveBars(doc.Blocks.Single(b => b.Name == block), doc, BuildFiles.None, EngineRig.Spec);
    }

    private static bool Sounds(short[][] take, int bar) => take[0].AsSpan((bar - 1) * P.Bar, P.Bar).IndexOfAnyExcept((short)0) >= 0;

    [Theory]
    [InlineData(Delay, 1 + 3)]    // 0.3 s x 15 echoes = 4.5 s, in bars of 2 s
    [InlineData(Reverb, 1 + 2)]   // the longest comb goes round for 2.8 s
    public async Task The_echo_goes_on_after_the_clip(string effect, int bars)
    {
        Assert.Equal(bars, Bars(Song(effect + Volume), "fx"));
        Assert.Equal(bars, Bars(Song(effect + Volume), "after"));   // what follows it is as long
        Assert.Equal(1, Bars(Song(effect + Volume), "lead"));
        (EngineRig rig, BuildReport built, _) = await BuildAsync(Song(effect + Volume));
        using (rig)
        {
            short[][] fx = P.Take(rig, built, "fx"), after = P.Take(rig, built, "after"), whole = P.Take(rig, built, "out");
            Assert.Equal(bars * P.Bar, fx[0].Length);
            Assert.Equal(bars * P.Bar, after[0].Length);
            Assert.True(Sounds(fx, 2) && Sounds(whole, 2) && Sounds(whole, 3));
            Assert.InRange(fx[0].Skip((bars * P.Bar) - 2000).Max(v => Math.Abs((int)v)), 0, 33);   // 60 dB down at the end
            Assert.Equal(8 * P.Bar, whole[0].Length);   // the song is not longer
        }
    }

    [Fact]
    public async Task An_old_song_and_the_old_word_keep_the_cut()
    {
        string old = Song(Delay + Volume, ample: 3), migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Contains("  ring-out " + EchoRing.Legacy, migrated, StringComparison.Ordinal);
        (EngineRig rig, BuildReport built, _) = await BuildAsync(old);
        (EngineRig rig2, BuildReport built2, _) = await BuildAsync(migrated);
        (EngineRig rig3, BuildReport built3, _) = await BuildAsync(Song(Delay + Volume));
        using (rig) using (rig2) using (rig3)
        {
            Assert.Equal(P.Bar, P.Take(rig, built, "fx")[0].Length);
            Assert.False(Sounds(P.Take(rig, built, "out"), 2));
            Assert.Equal(rig.MasterSha(built), rig2.MasterSha(built2));
            Assert.NotEqual(rig.MasterSha(built), rig3.MasterSha(built3));
        }
    }

    [Fact]
    public async Task Writing_the_default_changes_nothing()
    {
        (EngineRig rig, BuildReport built, _) = await BuildAsync(Song(Delay + Volume));
        (EngineRig rig2, BuildReport built2, _) = await BuildAsync(Song(Delay.Replace("  from", "  ring-out on\n  from", StringComparison.Ordinal) + Volume));
        using (rig) using (rig2) Assert.Equal(rig.MasterSha(built), rig2.MasterSha(built2));
    }

    [Theory]
    [InlineData(Delay)]
    [InlineData(Reverb)]
    [Trait("Speed", "Slow")]
    public async Task Exact_live_play_is_the_build(string effect)
    {
        (EngineRig rig, BuildReport built, AmpleDocument doc) = await BuildAsync(Song(effect + Volume, places: "at 2 for 1"));
        using (rig)
        {
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["hit"] = P.NotesOf(rig, built, "hit"), ["end"] = P.NotesOf(rig, built, "end") };
            foreach (string block in new[] { "fx", "after", "out" })
            {
                short[][] want = P.Take(rig, built, block);
                long length = want[0].LongLength;
                foreach ((long a, long b) in new[] { (0L, length), (P.Bar - 77, P.Bar + 5), (length - P.Bar, length) })
                {
                    Assert.Equal(0, P.Differ(new Planner(EngineRig.Spec, doc, notes, 8, P.FromStart).Range(block, a, b), want, a, b));
                    Planner local = new(EngineRig.Spec, doc, notes, 8, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 29, P.Bar, maxSegmentBars: 1), new StateLedger());
                    Assert.Equal(0, P.Differ(local.Range(block, a, b), want, a, b));
                }
            }
        }
    }

    // a block that works with the whole length of its sound, and an echo with a length of its own: as before
    [Theory]
    [InlineData("reverse after {\n  from fx.audio -> audio\n}\n")]
    [InlineData("fade after {\n  from fx.audio -> audio\n}\n")]
    [InlineData("volume after {\n  gain fadeout(1, 1)\n  from fx.audio -> audio\n}\n")]
    [InlineData("volume after at 1 for 1 {\n  from fx.audio -> audio\n}\n")]
    [InlineData("volume mid {\n  from fx.audio -> audio\n}\nreverse after {\n  from mid.audio -> audio\n}\n")]
    public void A_reader_that_counts_the_whole_length_keeps_it(string after) => Assert.Equal(1, Bars(Song(Delay + after), "fx"));

    [Theory]
    [InlineData("delay fx at 1 for 1 {")]
    [InlineData("delay fx {\n  enabled off")]
    [InlineData("delay fx {\n  mix 0 %")]
    public void An_echo_with_its_own_place_or_without_a_sound_does_not_grow(string head) =>
        Assert.Equal(1, Bars(Song(Delay.Replace("delay fx {", head, StringComparison.Ordinal) + Volume), "fx"));

    [Fact]
    public void Two_echoes_ring_one_after_the_other()
    {
        string room = "reverb room {\n  size 60 %\n  decay 70 %\n  from fx.audio -> audio\n}\n";
        Assert.Equal(1 + 3 + 2, Bars(Song(Delay + room, "room"), "room"));
    }

    [Fact]
    public void After_a_mixer_an_echo_is_on_the_time_of_the_song()
    {
        AmpleDocument doc = EngineRig.Parse(Song(Volume.Replace("from fx", "from lead", StringComparison.Ordinal)).Replace("from sum.audio", "from late.audio", StringComparison.Ordinal)
            + "delay late {\n  from sum.audio -> audio\n}\n");
        Assert.False(EchoRing.Rings(doc.Blocks.Single(b => b.Name == "late"), doc.Blocks, 4));
    }

    // worked out by hand: until 60 dB down
    [Theory]
    [InlineData("delay", "", 0.25 * 8)]                                        // 0.35^7 is 0.0006, and one more
    [InlineData("delay", "  time 100 ms\n  feedback 0 %\n", 0.1)]
    [InlineData("delay", "  time 0.5 s\n  feedback 50 %\n", 0.5 * 11)]
    [InlineData("delay", "  sync 1/8\n  feedback 50 %\n", 0.25 * 11)]          // half a quarter at 120 BPM
    [InlineData("delay", "  sync 1/8t\n  feedback 50 %\n", 0.5 / 3 * 11)]
    [InlineData("delay", "  time auto(1:100, 2:400)\n  feedback 0 %\n", 2)]    // a time that moves counts at its longest
    [InlineData("delay", "  feedback 0 %\n  echo { left 500 ms }\n", 0.6)]
    [InlineData("delay", "  time 100 ms\n  taps { count 8 }\n", 0.9)]
    [InlineData("delay", "  time 2000 ms\n  feedback 90 %\n", 20)]             // the limit
    [InlineData("delay", "  loop { freeze on }\n", 20)]
    [InlineData("reverb", "  room { time 3 s  predelay 100 ms }\n", 3.2)]
    [InlineData("reverb", "  room { model freeverb }\n", 20)]
    [InlineData("convolution", "  length 2\n  predelay 500\n", 2.5)]
    [InlineData("galactic", "", 20)]
    public void The_ring_lasts_until_the_echo_is_60_dB_down(string type, string lines, double seconds)
    {
        BlockNode block = EngineRig.Parse($"composition \"x\" {{ ample 4  tempo 120  master-seed 1 }}\n{type} fx {{\n{lines}}}\n").Blocks.Single();
        Assert.Equal(seconds, EchoRingLength.Seconds(block, 0.5), 3);
    }

    [Fact]
    public void The_values_of_a_block_that_says_nothing_are_those_of_the_templates()
    {
        foreach (string type in EchoRing.Types)
        {
            string Written(string name) => EngineRig.Spec.Templates[type].Parameters[name];
            string[] names = type switch { "delay" => ["time", "feedback"], "reverb" => ["size", "decay"], "convolution" => ["length", "predelay"], _ => [] };
            BlockNode Block(string lines) => EngineRig.Parse($"composition \"x\" {{ ample 4  tempo 120  master-seed 1 }}\n{type} fx {{\n{lines}}}\n").Blocks.Single();
            string all = string.Concat(names.Select(n => $"  {n} {Written(n)}\n"));
            Assert.Equal(EchoRingLength.Seconds(Block(all), 0.5), EchoRingLength.Seconds(Block(string.Empty), 0.5));
            Assert.Equal(EchoRing.On, Written(EchoRing.Parameter));
        }
    }

    [Fact]
    public void The_migration_asks_only_where_the_end_can_be_heard()
    {
        string[] Asked(string song) => [.. SoundChanges.Rows(EngineRig.Parse(song), 4).Where(r => r.Change.Key == "EchoRing.RingsFrom").Select(r => r.Hit.Block)];
        Assert.Equal(["fx"], Asked(Song(Delay + Volume, ample: 3)));
        Assert.Empty(Asked(Song(Delay + "reverse after {\n  from fx.audio -> audio\n}\n", ample: 3)));
        Assert.Empty(Asked(Song(Delay.Replace("fx {", "fx at 1 for 1 {", StringComparison.Ordinal) + Volume, ample: 3)));
        Assert.Contains(AmpleVersions.Steps, s => s is { Key: "EchoRing.RingsFrom", Choice: true, From: 3 });
    }
}
