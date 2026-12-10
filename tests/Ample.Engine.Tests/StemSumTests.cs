using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// The take of a bus (what <c>build --block bus --out</c> writes) is what the mix receives: a mono bus goes into a stereo mix on both sides at
/// its own level (no pan law), so the stems of a song with mono and stereo buses add up to the master. A tool that upmixes a mono stem with
/// -3 dB on each side (ffmpeg <c>-ac 2</c>) reads it 3 dB too low.
/// </summary>
[Trait("Category", "Engine")]
public sealed class StemSumTests
{
    private const string Song =
        "composition \"s\" { ample 2  tempo 120  master-seed 7 }\nmidi-clip c at 1 for 2 {\n  chords Am F\n}\n"
        + "piano p at 1 for 2 {\n  from c.notes -> notes\n}\n"
        + "bus mono-bus {\n  gain -12 dB\n  from p.audio -> audio1\n}\n"
        + "synth s at 1 for 2 {\n  from c.notes -> notes\n}\n"
        + "bus stereo-bus {\n  channels stereo\n  pan -12\n  gain -12 dB\n  from s.audio -> audio1\n}\n"
        + "compressor duck {\n  threshold -26 dB\n  ratio 1.4\n  reduction db\n  from mono-bus.audio -> audio\n  from stereo-bus.audio -> key\n}\n"
        + "bus mix {\n  inputs 2\n  from duck.audio -> audio1\n  from stereo-bus.audio -> audio2\n}\n"
        + "master m {\n  limiter 0 dB\n  from mix.audio -> audio\n}\n";

    private static StereoBuffer Take(EngineRig r, BuildReport report, string block)
    {
        string take = report.Blocks.Single(b => b.Block == block).TakeId!;
        TakeRecordData(r, take, out byte[] bytes);
        return ChannelAudio.Decode(bytes).Buffer;
    }

    private static void TakeRecordData(EngineRig r, string takeId, out byte[] bytes)
    {
        Ample.Storage.Takes.TakeRecord record = r.Bank.GetTake(takeId);
        Ample.Storage.Takes.TakeDataRef picked = record.Data.FirstOrDefault(d => d.Role is "audio" or "out" or "mixed" or "mix") ?? record.Data[0];
        using Stream s = r.Bank.OpenData(picked.DataId);
        using MemoryStream copy = new();
        s.CopyTo(copy);
        bytes = copy.ToArray();
    }

    [Fact]
    public async Task The_stems_of_mono_and_stereo_buses_add_up_to_the_master()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        BuildReport report = await r.Engine.BuildAsync(EngineRig.Parse(Song), new BuildOptions());
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        (StereoBuffer master, _) = ChannelAudio.Decode(r.Master(report));
        StereoBuffer duck = Take(r, report, "duck"), stereo = Take(r, report, "stereo-bus");
        Assert.True(duck.Left.SequenceEqual(duck.Right), "the ducked mono bus is mono");
        Assert.False(stereo.Left.SequenceEqual(stereo.Right), "the stereo bus has two different sides");

        double signal = 0, error = 0;
        foreach ((short[] Out, short[] A, short[] B) side in new[] { (master.Left, duck.Left, stereo.Left), (master.Right, duck.Right, stereo.Right) })
        {
            for (int i = 0; i < side.Out.Length; i++)
            {
                double sum = side.A[i] + (double)side.B[i];
                signal += sum * sum;
                error += (side.Out[i] - sum) * (side.Out[i] - sum);
            }
        }

        double db = 10 * Math.Log10(error / signal);
        Assert.True(db < -60, $"the stems differ from the master by {db:F1} dB");
    }
}
