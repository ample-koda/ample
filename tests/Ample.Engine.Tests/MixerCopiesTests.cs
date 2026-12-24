using System.Buffers.Binary;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The mixer without its whole-song copies (plan D step 10, piece 2b). The bytes are pinned by <see cref="MixerPinTests"/>; these tests hold the rest: the
/// reader in place gives the samples the decoders gave for the files the pins do not make, and a 16-bit mix allocates little more than its output.
/// </summary>
public sealed class MixerCopiesTests
{
    private const int Rate = 44100;

    internal static short[] Samples(int frames, int seed) => [.. Enumerable.Range(0, frames).Select(i => (short)(((i * (seed + 7919)) % 60001) - 30000))];

    // a stereo WAV as ffmpeg writes it: a LIST chunk before the data, so the samples do not start at byte 44
    private static byte[] WithList(byte[] wav)
    {
        byte[] list = [.. "LIST"u8, 6, 0, 0, 0, .. "INFOab"u8];
        byte[] bytes = [.. wav[..36], .. list, .. wav[36..]];
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), bytes.Length - 8);
        return bytes;
    }

    public static TheoryData<string> Files() => ["stereo", "stereo-list", "mono", "mono-short-claim", "mono-trailing", "float-stereo", "float-mono"];

    private static byte[] File(string name)
    {
        short[] l = Samples(5000, 1), r = Samples(5000, 2);
        return name switch
        {
            "stereo" => StereoWav.Encode(new StereoBuffer(l, r), Rate),
            "stereo-list" => WithList(StereoWav.Encode(new StereoBuffer(l, r), Rate)),
            "mono" => Wav.Encode(l, Rate),
            "mono-short-claim" => Wav.Encode(l, Rate)[..^1001],   // the header claims more samples than the file has
            "mono-trailing" => [.. Wav.Encode(l, Rate), .. "LIST"u8, 4, 0, 0, 0, .. "INFO"u8],   // a chunk after the samples: the claim is shorter
            "float-stereo" => FloatTake.Encode([.. l.Select(s => (s / 32768f) + 1e-5f)], [.. r.Select(s => s / 32768f)], Rate),
            _ => FloatTake.Encode([.. l.Select(s => (s / 32768f) + 1e-5f)], null, Rate),
        };
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void The_reader_in_place_gives_the_samples_the_decoders_give(string name)
    {
        byte[] bytes = File(name);
        (StereoBuffer both, _) = ChannelAudio.Decode(bytes);
        Pcm16 two = Wav.Read(bytes, mono: false);
        Assert.Equal(both.Length, two.Frames);
        Assert.Equal(both.Left, Enumerable.Range(0, two.Frames).Select(two.Left).ToArray());
        Assert.Equal(both.Right, Enumerable.Range(0, two.Frames).Select(two.Right).ToArray());

        (short[] mono, _) = Wav.Decode(bytes);
        Pcm16 one = Wav.Read(bytes, mono: true);
        Assert.Equal(mono.Length, one.Frames);
        Assert.Equal(mono, Enumerable.Range(0, one.Frames).Select(one.Left).ToArray());
    }
}

/// <summary>What a 16-bit mix allocates besides its output does not grow with the song: at most the scratch of one chunk (two sums in long). The
/// first version counted on the shared ScratchPool after a warm-up and failed in a full run by one chunk (526,980 bytes) when ScratchPoolTests set the
/// budget to 0 at the same time (piece 3b); it now measures with the pool off, alone in the pool's collection.</summary>
[Collection("Scratch pool (one static pool)")]
public sealed class MixerScratchTests : IDisposable
{
    private const int Rate = 44100;

    public void Dispose() => ScratchPool.BudgetBytes = 512L * 1024 * 1024;

    [Theory]
    [InlineData(true, 20)]
    [InlineData(false, 20)]
    [InlineData(true, 60)]
    [InlineData(false, 60)]
    public async Task A_16_bit_mix_allocates_its_output_and_one_chunk_of_scratch_at_most(bool stereo, int bars)
    {
        int frames = bars * Rate;
        Dictionary<string, byte[]> inputs = [];
        for (int k = 1; k <= 4; k++)
        {
            short[] l = Samples(frames, k);
            inputs["in" + k] = stereo ? StereoWav.Encode(new StereoBuffer(l, Samples(frames, k + 10)), Rate) : Wav.Encode(l, Rate);
        }

        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmixer b {\n  gains \"0 -3 -6 0\"\n  fader 80 %\n}\n\n"
            + "master out {\n  from b.audio -> audio\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates["mixer"], Rate, Rate, 1, bars, new HashSet<int>(Enumerable.Range(1, bars)), inputs, 0,
            FloatEveryEffectTests.ProjectFolder.Value);
        IBlockRenderer renderer = BuiltInRenderers.All.Single(r => r.BlockType == "mixer");
        await renderer.RenderAsync(request, CancellationToken.None);   // the JIT
        ScratchPool.BudgetBytes = 0;   // every rent is new, so what the mix needs is counted, not what the pool still holds
        long before = GC.GetAllocatedBytesForCurrentThread();
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        long output = outputs[0].Data.Length;
        long scratch = 2L * sizeof(long) * BuiltInRenderers.MixChunkFrames;

        // before step 10 it was the inputs decoded again, the sums in long as long as the song, the samples in arrays and the file: about 6 times the output
        Assert.True(allocated - output < scratch + (64 * 1024), $"{allocated} bytes allocated for {output} bytes of output (one chunk of scratch is {scratch})");
    }

    private static short[] Samples(int frames, int k) => MixerCopiesTests.Samples(frames, k);
}
