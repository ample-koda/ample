using System.Buffers.Binary;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The cut of the master's tail reads only the tail and copies the rest (MEM-3): the same bytes as the decoded cut it replaced, and no copies of the song.</summary>
public sealed class MasterTailCutTests
{
    private const int Rate = 1000;   // the longest tail is 30,000 frames and the quiet window 300

    // the cut as it was before MEM-3: the whole take decoded, cut and encoded again
    private static byte[] Reference(byte[] wav, long songEnd)
    {
        if (FloatTake.Is(wav))
        {
            (float[] left, float[] right, bool floatStereo, int floatRate) = FloatTake.Decode(wav);
            long floatEnd = MasterTail.EndFloat(floatStereo ? [left, right] : [left], songEnd, floatRate);
            if (floatEnd >= left.Length) return wav;
            return FloatTake.Encode(left.AsSpan(0, (int)floatEnd).ToArray(), floatStereo ? right.AsSpan(0, (int)floatEnd).ToArray() : null, floatRate);
        }

        (StereoBuffer both, int rate) = ChannelAudio.Decode(wav);
        bool stereo = ChannelAudio.IsStereo(wav);
        int end = (int)MasterTail.End(stereo ? [both.Left, both.Right] : [both.Left], songEnd, rate);
        if (end >= both.Left.Length) return wav;
        short[] l = both.Left.AsSpan(0, end).ToArray();
        return stereo ? StereoWav.Encode(new StereoBuffer(l, both.Right.AsSpan(0, end).ToArray()), rate) : Wav.Encode(l, rate);
    }

    // a sound to the end of the song, then a tail that rings for some frames (over the longest one, or not at all)
    private static float[] Sound(int length, int songEnd, int ring, int seed)
    {
        System.Random random = new(seed);
        float[] x = new float[length];
        for (int i = 0; i < length; i++)
        {
            double level = i < songEnd ? 0.8 : i < songEnd + ring ? 0.4 : i % 5000 == 0 ? 1e-6 : 0;
            x[i] = (float)(((random.NextDouble() * 2) - 1) * level);
        }

        return x;
    }

    private static byte[] Take(string kind, int length, int songEnd, int ring)
    {
        float[] l = Sound(length, songEnd, ring, 1), r = Sound(length, songEnd, ring / 2, 2);
        static short[] S(float[] x) => [.. x.Select(v => (short)(v * 32000))];
        byte[] wav = kind switch
        {
            "float stereo" or "float stereo, a chunk first" => FloatTake.Encode(l, r, Rate),
            "float mono" => FloatTake.Encode(l, null, Rate),
            "16-bit mono" => Wav.Encode(S(l), Rate),
            _ => StereoWav.Encode(new StereoBuffer(S(l), S(r)), Rate),
        };
        if (!kind.EndsWith("a chunk first", StringComparison.Ordinal)) return wav;
        byte[] chunk = [.. wav[..36], .. "LIST"u8, 4, 0, 0, 0, 1, 2, 3, 4, .. wav[36..]];
        BinaryPrimitives.WriteInt32LittleEndian(chunk.AsSpan(4), chunk.Length - 8);
        return chunk;
    }

    [Theory]
    [InlineData("float stereo")]
    [InlineData("float mono")]
    [InlineData("16-bit stereo")]
    [InlineData("16-bit mono")]
    [InlineData("float stereo, a chunk first")]
    [InlineData("16-bit stereo, a chunk first")]
    public void The_cut_gives_the_bytes_of_the_decoded_cut(string kind)
    {
        foreach ((int length, int songEnd, int ring) in new[]
            { (0, 0, 0), (1, 0, 0), (1, 1, 0), (5000, 5000, 0), (5000, 6000, 0), (5001, 5000, 1), (5299, 5000, 40), (36001, 5003, 777), (36000, 5000, 0),
              (40000, 5000, 40000), (35000, 5000, 29990), (36000, 0, 100) })
        {
            byte[] take = Take(kind, length, songEnd, ring);
            byte[] cut = MasterTail.Cut(take, songEnd);
            Assert.True(Reference(take, songEnd).AsSpan().SequenceEqual(cut), $"{kind}: {length} frames, the song ends at {songEnd}, {ring} frames ring");
        }
    }

    [Theory]
    [InlineData("float stereo")]
    [InlineData("float mono")]
    [InlineData("16-bit stereo")]
    [InlineData("16-bit mono")]
    public void The_cut_of_a_long_take_allocates_its_output_and_the_tail(string kind)
    {
        const int SongEnd = 2_000_000;
        byte[] take = Take(kind, SongEnd + 31_000, SongEnd, 500);
        MasterTail.Cut(take, SongEnd);
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] cut = MasterTail.Cut(take, SongEnd);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(cut.Length < take.Length, "nothing was cut");

        // the tail in one float array a channel is 31,000 x 8 bytes at most; before MEM-3 the take was decoded and encoded: 3 to 6 times the output
        Assert.True(allocated < cut.Length + 400_000, $"{allocated} bytes allocated for {cut.Length} bytes of output");
    }
}
