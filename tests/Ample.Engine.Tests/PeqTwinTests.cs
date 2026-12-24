using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The live twin of a peq gives the samples of its take; a follow measures through it (Transcendence: 4 s of a cold exact open, 2026-12-21). Its samples are
/// compared from the start and from a place inside the song, in ample 2, bit for bit (the float path is compared within a bound in <c>PulseFloatSegmentTests</c>).
/// </summary>
public sealed class PeqTwinTests
{
    private static string Song(int ample, int bars) =>
        $"composition \"peq\" {{ ample {ample}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip chords at 1 for {bars} {{\n  chords Am F C G\n}}\n"
        + $"synth lead at 1 for {bars} {{\n  wave saw\n  from chords.notes -> notes\n}}\n"
        + "peq tone {\n  band1_type lowcut\n  band1_hz 220 Hz\n  band2_hz 520 Hz\n  band2_gain -2 dB\n  band3_hz 3000 Hz\n  band3_gain 4 dB\n"
        + "  from lead.audio -> audio\n}\n"
        + "master master {\n  from tone.audio -> audio\n}\n";

    [Fact]
    public async Task A_peq_twin_gives_the_samples_of_its_take()
    {
        const int Bars = 8;
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(2, Bars));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        foreach ((long a, long b) in new[] { (0L, (long)P.Bar * Bars), (P.Bar * 3L + 1234, P.Bar * 5L + 77) })
        {
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart);
            Assert.Equal(0, P.Differ(planner.Range("tone", a, b), P.Take(rig, report, "tone"), a, b));
        }
    }

    // sound, eight bars of silence (the memories ring down into subnormal numbers, which the 16-bit twins set to 0: SettledStateTests), then sound again:
    // the twins of a resonant filter with a moving cutoff and of a peq after it are still their takes, from the start and from inside the silence
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task After_a_long_silence_the_twins_of_a_resonant_filter_and_a_peq_give_their_takes()
    {
        string song = "composition \"quiet\" { ample 2  tempo 120  master-seed 7 }\n"
            + "midi-clip early at 1 for 2 {\n  chords Am F\n}\n"
            + "midi-clip late at 11 for 2 {\n  chords C G\n}\n"
            + "synth a at 1 for 2 {\n  wave saw\n  from early.notes -> notes\n}\n"
            + "synth b at 11 for 2 {\n  wave saw\n  from late.notes -> notes\n}\n"
            + "mixer both {\n  from a.audio -> audio1\n  from b.audio -> audio2\n}\n"
            + "filter sweep {\n  type lowpass\n  slope 24\n  resonance 16 %\n  cutoff auto(1:5200, 6:900, 12:7000)\n  from both.audio -> audio\n}\n"
            + "peq tone {\n  band1_type lowcut\n  band1_hz 220 Hz\n  band2_hz 520 Hz\n  band2_gain -2 dB\n  band3_hz 3200 Hz\n  band3_gain 1 dB\n"
            + "  from sweep.audio -> audio\n}\n"
            + "master master {\n  from tone.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["early"] = P.NotesOf(rig, report, "early"), ["late"] = P.NotesOf(rig, report, "late") };
        foreach (string block in new[] { "sweep", "tone" })
        {
            short[][] take = P.Take(rig, report, block);
            int songBars = (int)((take[0].Length + P.Bar - 1) / P.Bar);   // the build's song runs on with the tails after the last note
            Assert.True(take[0].Skip(P.Bar * 11).Any(s => s != 0), $"{block} sounds again after the silence");
            foreach ((long a, long b) in new[] { (0L, (long)take[0].Length), (P.Bar * 7L + 99, (long)take[0].Length) })
            {
                Planner planner = new(EngineRig.Spec, doc, notes, songBars, P.FromStart);
                Assert.Equal(0, P.Differ(planner.Range(block, a, b), take, a, b));
            }
        }
    }
}
