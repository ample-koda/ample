using System.Buffers.Binary;
using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// An input is placed as bytes (MEM-3): the same file as the decoded and encoded placement it replaced, with no copy of the song beside it, and the take
/// itself when it has the frames wanted already.
/// </summary>
public sealed class BlockTimingPlaceBytesTests
{
    // the placement as it was before MEM-3: every channel unpacked, moved and packed again
    private static byte[] Reference(byte[] audio, long offset, int wanted)
    {
        T[] Moved<T>(T[] samples)
        {
            T[] placed = new T[wanted];
            int source = (int)Math.Min(samples.Length, Math.Max(0, -offset)), target = (int)Math.Min(placed.Length, Math.Max(0, offset));
            int count = Math.Min(samples.Length - source, placed.Length - target);
            if (count > 0) samples.AsSpan(source, count).CopyTo(placed.AsSpan(target));
            return placed;
        }

        if (FloatTake.Is(audio))
        {
            (float[] left, float[] right, bool stereo, int floatRate) = FloatTake.Decode(audio);
            return FloatTake.Encode(Moved(left), stereo ? Moved(right) : null, floatRate);
        }

        if (ChannelAudio.IsStereo(audio))
        {
            (StereoBuffer both, int stereoRate) = ChannelAudio.Decode(audio);
            return StereoWav.Encode(new StereoBuffer(Moved(both.Left), Moved(both.Right)), stereoRate);
        }

        (short[] samples, int rate) = Wav.Decode(audio);
        return Wav.Encode(Moved(samples), rate);
    }

    private static byte[] Take(string kind, int frames)
    {
        Random random = new(frames + 5);
        float[] Side() => [.. Enumerable.Range(0, frames).Select(i => i % 11 == 3 ? -0f : (float)((random.NextDouble() * 3) - 1.5))];
        short[] Whole() => [.. Side().Select(v => (short)(v * 20000))];
        byte[] wav = kind switch
        {
            "float mono" => FloatTake.Encode(Side(), null, 48000),
            "float stereo" or "float stereo, a chunk first" => FloatTake.Encode(Side(), Side(), 48000),
            "16-bit mono" or "16-bit mono, bytes after" => Wav.Encode(Whole(), 44100),
            _ => StereoWav.Encode(new StereoBuffer(Whole(), Whole()), 44100),
        };
        if (kind.EndsWith("bytes after", StringComparison.Ordinal)) return [.. wav, 1, 2, 3, 4];
        if (!kind.EndsWith("a chunk first", StringComparison.Ordinal)) return wav;
        byte[] chunk = [.. wav[..36], .. "LIST"u8, 4, 0, 0, 0, 1, 2, 3, 4, .. wav[36..]];
        BinaryPrimitives.WriteInt32LittleEndian(chunk.AsSpan(4), chunk.Length - 8);
        return chunk;
    }

    [Theory]
    [InlineData("float mono")]
    [InlineData("float stereo")]
    [InlineData("float stereo, a chunk first")]
    [InlineData("16-bit mono")]
    [InlineData("16-bit mono, bytes after")]
    [InlineData("16-bit stereo")]
    [InlineData("16-bit stereo, a chunk first")]
    public void A_placed_input_has_the_bytes_of_the_decoded_placement(string kind)
    {
        foreach (int frames in new[] { 0, 1, 7, 24, 50 })
        {
            byte[] audio = Take(kind, frames);
            byte[] before = [.. audio];
            foreach (int perBar in new[] { 1, 3, 8 })
            {
                foreach (int bars in new[] { 0, 1, 3, 9 })
                {
                    for (int origin = -2; origin < 9; origin++)
                    {
                        BarRange range = new(2, bars);
                        byte[] placed = BlockTiming.Place(audio, origin, range, perBar);
                        Assert.True(Reference(audio, (long)(origin - 2) * perBar, bars * perBar).AsSpan().SequenceEqual(placed),
                            $"{kind}: {frames} frames from bar {origin}, {bars} bars of {perBar}");
                    }
                }
            }

            Assert.Equal(before, audio);
        }
    }

    [Theory]
    [InlineData("float stereo", true)]
    [InlineData("float mono", true)]
    [InlineData("16-bit stereo", true)]
    [InlineData("16-bit mono", true)]
    [InlineData("16-bit mono, bytes after", false)]   // its bytes are not those our own writer gives, so it is written again
    [InlineData("float stereo, a chunk first", false)]
    public void A_take_that_fits_is_given_back_itself_and_any_other_costs_its_output(string kind, bool itself)
    {
        const int Frames = 200_000;
        byte[] audio = Take(kind, Frames);
        Assert.Equal(itself, ReferenceEquals(audio, BlockTiming.Place(audio, 1, new BarRange(1, 2), Frames / 2)));
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] placed = BlockTiming.Place(audio, 2, new BarRange(1, 3), Frames / 2);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // before MEM-3 every channel was there three times: 4 times the output
        Assert.True(allocated < placed.Length + 4096, $"{allocated} bytes allocated for {placed.Length} bytes of output");
    }
}
