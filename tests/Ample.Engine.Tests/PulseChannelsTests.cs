using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Pulse makes an effect's twin for the output its reader reads and for the channels of its input, as Fuse and Build do: a pan after a mono synth uses the
/// equal-power table, a splitter read at its left output gives that side only, and a compressor 2.0 after a delay 2.0 that makes a mono synth stereo
/// runs two lanes (the model names the compressor's main output "out").
/// </summary>
public sealed class PulseChannelsTests
{
    private const int Bars = 4;

    private static readonly string Head = P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
        + $"bass pad at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n";

    public static TheoryData<string, string> Songs() => new()
    {
        { "pan after a mono synth", "pan p0 {\n  pan 20\n  from pad.audio -> audio\n}\nmaster master {\n  from p0.audio -> audio\n}\n" },
        {
            "the left output of a splitter",
            "pan p0 {\n  pan 20\n  channels stereo\n  from pad.audio -> audio\n}\nsplitter s0 {\n  from p0.audio -> audio\n}\n"
            + "volume v0 {\n  gain -3 dB\n  from s0.left -> audio\n}\nmaster master {\n  from v0.audio -> audio\n}\n"
        },
        {
            "a 2.0 compressor after a 2.0 delay that widens",
            "delay d0 {\n  time 250 ms\n  feedback 45 %\n  echo { mode pingpong }\n  from pad.audio -> audio\n}\n"
            + "compressor c0 {\n  threshold -30 dB\n  ratio 6\n  detector { lookahead 2 ms }\n  from d0.audio -> audio\n}\nmaster master {\n  from c0.audio -> audio\n}\n"
        },
    };

    [Theory]
    [MemberData(nameof(Songs))]
    public async Task A_twin_is_made_for_its_output_and_the_channels_of_its_input(string what, string tail)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = EngineRig.Parse(Head + tail);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        short[][] want = P.Take(rig, report, "master");
        long a = P.Bar + 777, b = (2L * P.Bar) + 99;
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart);
        Assert.True(P.Differ(planner.Range("master", a, b), want, a, b) == 0, what);
        Assert.Contains(want[0][(int)a..(int)b], s => Math.Abs(s) > 500);
    }
}
