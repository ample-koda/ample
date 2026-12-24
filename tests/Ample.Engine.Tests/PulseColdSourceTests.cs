using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A speech block has no live twin: Pulse renders it once when the song opens (the take is not on disk before) and plays that rendering. A sequencer plays live from
/// its twin (nothing is rendered first). Either way a cold start gives sound and, in Exact, the frames of Build in 16 bit and in float.
/// </summary>
public sealed class PulseColdSourceTests(ITestOutputHelper output)
{
    private const string Sequence = "  sequence {\n    sequencer 1\n    channel lead notes wave=triangle vol=-10\n    pattern a bars=1\n"
        + "      lead 1:0:1:69:96 1:1:1:72:96 1:2:2:76:96\n    playlist\n      clip a track=1 at=1 for=2\n  }\n";

    private static string Song(string head, string block) =>
        $"composition \"cold\" {{ {head} tempo 120 master-seed 7 }}\n{block}master master {{\n  from src.audio -> audio\n}}\n";

    public static TheoryData<string, string, string> Cases => new()
    {
        { "speech 16-bit", "ample 1", "speech src at 1 for 2 {\n  text \"hello world\"\n}\n" },
        { "speech float", "ample 3", "speech src at 1 for 2 {\n  text \"hello world\"\n}\n" },
        { "sequencer 16-bit", "ample 1", "sequencer src at 1 for 2 {\n" + Sequence + "}\n" },
        { "sequencer float", "ample 3", "sequencer src at 1 for 2 {\n" + Sequence + "}\n" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Speed", "Slow")]
    public async Task A_cold_start_renders_the_source_once_and_plays_Builds_frames(string name, string head, string block)
    {
        string song = Song(head, block);
        const int Frames = 2 * P.Bar;
        using EngineRig built = await EngineRig.CreateAsync();
        BuildReport report = await built.Engine.BuildAsync(EngineRig.Parse(song));
        BlockResult master = report.Blocks.Single(b => b.Block == "master");
        Assert.True(master.TakeId is not null, $"Build: {master.Status} {master.Message}");
        TakeRecord take = built.Bank.GetTake(master.TakeId!);
        using MemoryStream wav = new();
        using (Stream data = built.Bank.OpenData(take.Data.First(d => d.Role is "mix" or "audio" or "out" or "master").DataId)) data.CopyTo(wav);
        bool floats = FloatTake.Is(wav.ToArray());
        float[] wantL = [], wantR = [];
        short[][] want = [];
        if (floats) (wantL, wantR, _, _) = FloatTake.Decode(wav.ToArray());
        else want = P.Take(built, report, "master");

        using EngineRig fresh = await EngineRig.CreateAsync();   // a project that never built the song: no take on disk
        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(song), fresh.ProjectRoot,
            PulseOptions.Default with { Mode = PulseMode.Exact }, output.WriteLine);
        Assert.Equal(floats, session.Input.HasFloat);
        session.Input.Seek(0);
        int got = 0, differ = 0, loud = 0;
        float[] fl = new float[512], fr = new float[512];
        short[] sl = new short[512], sr = new short[512];
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        while (got < Frames && watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            int n = floats ? session.Input.PullFloat(fl, fr) : session.Input.Pull(sl, sr);
            if (n == 0) Thread.Sleep(2);   // test-pattern-ok: the session renders in the background and has no hook to wait on; the loop has a 60 s cap
            for (int i = 0; i < n; i++)
            {
                if (floats)
                {
                    bool same = BitConverter.SingleToInt32Bits(fl[i]) == BitConverter.SingleToInt32Bits(wantL[got + i])
                        && BitConverter.SingleToInt32Bits(fr[i]) == BitConverter.SingleToInt32Bits(wantR[got + i]);
                    if (!same) differ++;
                    if (Math.Abs(fl[i]) > 0.001f) loud++;
                }
                else
                {
                    if (sl[i] != want[0][got + i] || sr[i] != want[1][got + i]) differ++;
                    if (Math.Abs((int)sl[i]) > 30) loud++;
                }
            }

            got += n;
        }

        output.WriteLine($"{name}: {got} frames, {loud} audible, {differ} differ from Build");
        Assert.True(got >= Frames, "no sound before the timeout");
        Assert.True(loud > 1000, "the source is silent");
        Assert.Equal(0, differ);
    }
}
