using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The streaming twin of the physical block, for every model of <see cref="PhysicalModels.All"/> (all groups): the whole take bit for bit, a start in the
/// middle from a saved state, a restart, live notes, and no allocation while it plays.
/// </summary>
public sealed class PhysicalStreamTests
{
    private const int Bars = 3;

    public static TheoryData<string> Models() => [.. PhysicalModels.All.Keys.Order()];

    // notes that overlap, a gap, a note tied across a bar line (each piece ends inside its bar), velocities that move
    private const string Melody = "1:0:1.5:57:80 1:1:1:64:100 1:2.5:0.75:60:70 2:0:2:55:110 2:1:0.5:67:60 2:3.5:0.5:62:90;tie=1 3:0:0.5:62:90;tie=1 3:2:1:69:100";

    private static string Song(string model, string extra = "") =>
        "composition \"twin\" { ample 2  tempo 120  master-seed 7 }\n"
        + $"midi-clip tune at 1 for {Bars} {{\n  notes \"{Melody}\"\n}}\n"
        + $"physical inst at 1 for {Bars} {{\n  model {model}\n{extra}  from tune.notes -> notes\n}}\n"
        + "master master {\n  from inst.audio -> audio\n}\n";

    private sealed record Built(AmpleDocument Doc, byte[] Notes, short[][] Take);

    private static async Task<Built> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return new Built(doc, P.NotesOf(rig, report, "tune"), P.Take(rig, report, "inst"));
    }

    private static IStreamingInstrument Twin(Built built)
    {
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "inst");
        StreamTiming timing = new StreamTiming(1, P.Bar, P.Rate, P.Rate, 4, AmpleVersions.Of(built.Doc), false, false);   // the version of the song, as FuseChain passes it
        return StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], built.Notes, timing, Bars,
            BuildEngine.SongSeed(built.Doc, node), string.Empty) ?? throw new InvalidOperationException("no twin");
    }

    private static short[][] Play(IStreamingInstrument twin, long from, long to, int buffer = 777)
    {
        short[][] y = [new short[to - from], new short[to - from]];
        int[] chunk = new int[2 * buffer];
        for (long at = from; at < to; at += buffer)
        {
            int n = (int)Math.Min(buffer, to - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                y[0][at - from + f] = (short)chunk[2 * f];
                y[1][at - from + f] = (short)chunk[(2 * f) + 1];
            }
        }

        return y;
    }

    private static int Differ(short[][] got, short[][] take, long from)
    {
        for (int ch = 0; ch < 2; ch++)
        {
            for (int i = 0; i < got[ch].Length; i++)
            {
                if (got[ch][i] != take[ch][from + i]) return (int)from + i;
            }
        }

        return -1;
    }

    [Theory]
    [MemberData(nameof(Models))]
    [Trait("Speed", "Slow")]
    public async Task The_twin_is_the_take_and_a_start_from_a_saved_state_goes_on_as_the_take(string model)
    {
        Built built = await BuildAsync(Song(model));
        long length = built.Take[0].Length;
        Assert.Contains(built.Take[0], v => Math.Abs((int)v) > 30);
        IStreamingInstrument whole = Twin(built);
        Assert.Equal(-1, Differ(Play(whole, 0, length), built.Take, 0));

        // a state saved in the middle of a note, put into a new twin after a jump
        long at = P.Bar + 12345;
        ISeekableInstrument first = (ISeekableInstrument)Twin(built);
        Play(first, 0, at);
        long[] state = first.SaveState();
        ISeekableInstrument second = (ISeekableInstrument)Twin(built);
        Assert.False(second.SkipTo(at));
        second.RestoreState(state);
        Assert.Equal(at, second.Position);
        Assert.Equal(-1, Differ(Play(second, at, length), built.Take, at));

        // a restart plays the take again from its start
        whole.Restart();
        Assert.Equal(-1, Differ(Play(whole, 0, P.Bar), built.Take, 0));
    }

    [Fact]
    public async Task A_pressure_curve_and_a_gain_play_in_the_twin_as_in_the_take()
    {
        Built built = await BuildAsync(Song("clarinet", "  pressure auto(1:20, 3:90)\n  gain -4 dB\n"));
        Assert.Equal(-1, Differ(Play(Twin(built), 0, built.Take[0].Length), built.Take, 0));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_live_note_sounds_beside_the_take()
    {
        Built built = await BuildAsync(Song("plucked"));
        IStreamingInstrument twin = Twin(built);
        Play(twin, 0, P.Bar * 2);   // bar 3 starts with a gap of two beats
        Assert.True(twin.NoteOn(72, 110));
        short[][] y = Play(twin, P.Bar * 2, (P.Bar * 2) + 4410);
        Assert.NotEqual(-1, Differ(y, built.Take, P.Bar * 2));
        twin.NoteOff(72);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public async Task Playing_allocates_nothing(string model)
    {
        Built built = await BuildAsync(Song(model));
        IStreamingInstrument twin = Twin(built);
        int[] chunk = new int[960];
        // every pass plays the take again from its start, the first half second unmeasured; a twin that makes garbage makes it in every pass
        Assert.Equal(0, SteadyAllocation.Minimum(() =>
        {
            twin.Restart();
            Play(twin, 0, P.Rate / 2, 480);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 2 * P.Rate / 480; i++) twin.Render(chunk, 480, 2);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }));
    }
}
