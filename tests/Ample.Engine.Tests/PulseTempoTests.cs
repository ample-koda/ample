using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The planner's bar is Build's bar for the song's tempo (BuildEngine.Clock), not 88,200 frames (120 BPM). At 145 BPM a bar is 72,993 frames; every song of the
/// owner is between 136 and 147 BPM. The song uses what reads a bar on the song's time: the notes' bars, a block placed later, a mixer, a fade and a vocoder.
/// </summary>
public sealed class PulseTempoTests(ITestOutputHelper output)
{
    private const int Bars = 8;

    private static string Song(int tempo) => $"composition \"plan\" {{ ample 1  tempo {tempo}  master-seed 7 }}\n"
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Dm Am E F\n}}\n"
        + $"synth lead at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + "piano pad at 4 for 4 {\n  from chords.notes -> notes\n}\n"
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\n"
        + "volume swell {\n  gain fadeout(4, 3)\n  from echo.audio -> audio\n}\n"
        + "mixer mix {\n  from swell.audio -> audio1\n  from pad.audio -> audio2\n}\n"
        + "vocoder v {\n  from lead.audio -> carrier\n  from pad.audio -> modulator\n}\n"
        + "master master {\n  from mix.audio -> audio\n}\n";

    [Theory]
    [InlineData(145, 72993)]
    [InlineData(137, 77255)]
    [InlineData(120, 88200)]
    [Trait("Speed", "Slow")]
    public async Task A_song_at_another_tempo_is_Builds_take_with_a_bar_of_Builds_length(int tempo, int frames)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(tempo));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.True(report.Blocks.All(b => b.Status != "failed"), string.Join("; ", report.Blocks.Where(b => b.Status == "failed").Select(b => b.Block + ": " + b.Message)));
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart);
        Assert.Equal(frames, planner.Bar);
        Assert.Equal(frames, BuildEngine.Clock(doc).SamplesPerBar);
        foreach (string block in new[] { "lead", "pad", "echo", "swell", "mix", "v", "master" })
        {
            short[][] want = P.Take(rig, report, block);
            long length = planner.Length(block);
            Assert.Equal(want[0].LongLength, length);
            foreach ((long a, long b) in new[] { (0L, length), (3L * planner.Bar + 777, 5L * planner.Bar + 3), (length - planner.Bar - 5, length) })
            {
                int differ = P.Differ(new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart).Range(block, a, b), want, a, b);
                output.WriteLine($"{tempo} BPM {block} [{a}, {b}): {differ} differ");
                Assert.Equal(0, differ);
            }
        }

        // the keys of the segments follow the same bar: a key over a bar is made, and two different bars of the lead have different keys
        Planner keys = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger());
        Assert.NotEqual(keys.SegKey("master", 0, planner.Bar), keys.SegKey("master", 5L * planner.Bar, 6L * planner.Bar));
    }
}
