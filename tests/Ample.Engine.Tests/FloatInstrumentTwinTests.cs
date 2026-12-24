using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The float twin against the float take for the built-in instruments in ample 3: <see cref="IFloatInstrument.RenderFloat"/> gives the take's samples one
/// for one, the take is a float take, and the same song at ample 2 is a 16-bit take. These need the table moves of plan/float-ample4/INSTRUMENTS.md.
/// </summary>
public sealed class FloatInstrumentTwinTests
{
    private const int Bars = 2;
    private const string Melody = "1:0:1.5:57:110 1:1:1:64:120 1:2.5:0.75:60:127 2:0:2:55:127 2:1:0.5:67:120 2:3.5:0.5:62:127";

    public static TheoryData<string, string> Families() => new()
    {
        { "piano", "piano inst at 1 for 2 {\n  from tune.notes -> notes\n}\n" },
        { "bass", "bass inst at 1 for 2 {\n  from tune.notes -> notes\n}\n" },
        { "drums", "drums inst at 1 for 2 {\n  pattern beat-A\n}\n" },
        { "click", "click inst at 1 for 2 {\n}\n" },
        { "silence", "silence inst at 1 for 2 {\n}\n" },
        { "synth", "synth inst at 1 for 2 {\n  from tune.notes -> notes\n}\n" },
        { "delay-llama", "delay-llama inst at 1 for 2 {\n  from tune.notes -> notes\n}\n" },
        { "delay-llama-echo", "delay-llama inst at 1 for 2 {\n  unison 3\n  echo 40\n  from tune.notes -> notes\n}\n" },
        { "opl", "opl inst at 1 for 2 {\n  preset wide-organ\n  from tune.notes -> notes\n}\n" },
        { "macro", "macro inst at 1 for 2 {\n  from tune.notes -> notes\n}\n" },
        { "synth-filtered", "synth inst at 1 for 2 {\n  wave saw\n  cutoff 1800\n  gain 9\n  from tune.notes -> notes\n}\n" },
    };

    private static string Song(int ample, string block) =>
        $"composition \"twin\" {{ ample {ample}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip tune at 1 for {Bars} {{\n  notes \"{Melody}\"\n}}\n" + block
        + "master master {\n  from inst.audio -> audio\n}\n";

    private static async Task<(AmpleDocument Doc, byte[] Notes, byte[] Take)> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult result = report.Blocks.Single(b => b.Block == "inst");
        Assert.True(result.TakeId is not null, $"inst: {result.Status} {result.Message}");
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "mix" or "audio" or "out").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        byte[] notes = report.Blocks.Single(b => b.Block == "tune").TakeId is { } tune ? NotesOf(rig, tune) : [];
        return (doc, notes, ms.ToArray());
    }

    private static byte[] NotesOf(EngineRig rig, string takeId)
    {
        TakeRecord take = rig.Bank.GetTake(takeId);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role == "notes").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return ms.ToArray();
    }

    [Theory]
    [MemberData(nameof(Families))]
    public async Task The_float_twin_gives_the_samples_of_the_float_take(string family, string block)
    {
        (AmpleDocument doc, byte[] notes, byte[] take) = await BuildAsync(Song(3, block));
        Assert.True(FloatTake.Is(take), family);
        (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(take);
        BlockNode node = doc.Blocks.Single(b => b.Name == "inst");
        StreamTiming timing = new StreamTiming(1, P.Bar, P.Rate, P.Rate, 4, AmpleVersions.Of(doc), false, true);
        IStreamingInstrument twin = StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], notes, timing, Bars, BuildEngine.SongSeed(doc, node), string.Empty)
            ?? throw new InvalidOperationException(family + ": no twin");
        IFloatInstrument floating = Assert.IsAssignableFrom<IFloatInstrument>(twin);
        Assert.True(floating.GivesFloat, family);
        int frames = Math.Min(left.Length, Bars * P.Bar);
        float[] got = new float[frames * 2];
        for (int at = 0; at < frames; at += 1000)
        {
            int n = Math.Min(1000, frames - at);
            floating.RenderFloat(got.AsSpan(at * 2, n * 2), n, 2);
        }

        for (int i = 0; i < frames; i++)
        {
            Assert.True(got[i * 2] == left[i], $"{family} left at {i}: {got[i * 2]} against {left[i]}");
            Assert.True(got[(i * 2) + 1] == (stereo ? right[i] : left[i]), $"{family} right at {i}");
        }
    }

    [Theory]
    [MemberData(nameof(Families))]
    [Trait("Speed", "Slow")]
    public async Task The_same_song_at_ample_3_is_a_16_bit_take(string family, string block)
    {
        (_, _, byte[] take) = await BuildAsync(Song(2, block));
        Assert.False(FloatTake.Is(take), family);
    }

    // Build's per-block word wins over the song: a delay-llama or macro with takes 16 writes 16 bits, and its twin gives those steps, not floats
    [Theory]
    [InlineData("delay-llama")]
    [InlineData("macro")]
    public async Task A_block_with_takes_16_in_an_ample_3_song_has_a_16_bit_twin_that_is_its_take(string type)
    {
        (AmpleDocument doc, byte[] notes, byte[] take) = await BuildAsync(Song(3, $"{type} inst at 1 for 2 {{\n  takes 16\n  from tune.notes -> notes\n}}\n"));
        Assert.False(FloatTake.Is(take), type);
        (StereoBuffer expected, _) = ChannelAudio.Decode(take);
        BlockNode node = doc.Blocks.Single(b => b.Name == "inst");
        StreamTiming timing = new StreamTiming(1, P.Bar, P.Rate, P.Rate, 4, AmpleVersions.Of(doc), false, true);
        IStreamingInstrument twin = StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], notes, timing, Bars, BuildEngine.SongSeed(doc, node), string.Empty)
            ?? throw new InvalidOperationException(type + ": no twin");
        Assert.False(twin is IFloatInstrument { GivesFloat: true }, type);
        int frames = Math.Min(expected.Left.Length, Bars * P.Bar);
        int[] got = new int[frames * 2];
        for (int at = 0; at < frames; at += 1000)
        {
            int n = Math.Min(1000, frames - at);
            twin.Render(got.AsSpan(at * 2, n * 2), n, 2);
        }

        for (int i = 0; i < frames; i++)
        {
            Assert.True(got[i * 2] == expected.Left[i], $"{type} left at {i}");
            Assert.True(got[(i * 2) + 1] == expected.Right[i], $"{type} right at {i}");
        }
    }
}
