using Ample.Audio.Engine;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// A take is packed with one byte plane per byte of its samples (plan D step 4b, 2026-12-19): a float take with four planes, a 24 bit take with three, a
/// 16 bit take in the first format byte for byte. Every container gives the same bytes back, and decoding holds at most the take and its first plane.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class TakeCodecPlanesTests
{
    // a song-like float take: a tone with a slow swell, a quiet stretch and silence at the end
    private static byte[] FloatTake(int frames)
    {
        float[] left = new float[frames], right = new float[frames];
        for (int i = 0; i < frames * 3 / 4; i++)
        {
            float swell = 0.2f + (0.6f * i / frames);
            left[i] = swell * MathF.Sin(i * 0.031f);
            right[i] = swell * MathF.Sin((i * 0.031f) + 0.4f);
        }

        return Ample.Audio.Engine.FloatTake.Encode(left, right, 44100);
    }

    private static byte[] Packed(byte[] plain)
    {
        using MemoryStream packed = new();
        TakeCodec.Encode(plain, packed);
        return packed.ToArray();
    }

    private static byte[] Unpacked(byte[] packed) => TakeCodec.Decode(new MemoryStream(packed));

    [Fact]
    public void A_float_take_has_four_planes_and_comes_back_whole_and_smaller_than_with_two()
    {
        byte[] plain = FloatTake(200_000);
        Assert.Equal(4, TakeCodec.Planes(plain));
        byte[] packed = Packed(plain);
        Assert.Equal(2, packed[4]);   // the wide format
        Assert.Equal(4, packed[13]);
        Assert.Equal(plain, Unpacked(packed));

        // the same bytes read as 16 bit (the first format): four planes must be smaller
        byte[] asSixteen = (byte[])plain.Clone();
        asSixteen[34] = 16;
        int twoPlanes = Packed(asSixteen).Length;
        Assert.True(packed.Length < twoPlanes * 0.9, $"four planes {packed.Length} bytes, two planes {twoPlanes}");
    }

    [Theory]
    [InlineData(32, 0)]
    [InlineData(32, 1)]
    [InlineData(32, 3)]
    [InlineData(24, 2)]
    [InlineData(16, 1)]
    public void Every_width_comes_back_whole_also_with_bytes_after_the_last_sample(short bits, int extra)
    {
        byte[] take = FloatTake(30_000);
        take[34] = (byte)bits;
        byte[] plain = [.. take, .. Enumerable.Range(1, extra).Select(i => (byte)(i * 37))];
        Assert.Equal(bits == 16 ? 2 : bits / 8, TakeCodec.Planes(plain));
        Assert.Equal(plain, Unpacked(Packed(plain)));
    }

    [Theory]
    [InlineData(32, 0)]
    [InlineData(32, 3)]
    [InlineData(24, 2)]
    [InlineData(16, 1)]
    public void The_seekable_reader_gives_the_same_bytes_from_every_place_and_in_reads_of_every_size(short bits, int extra)
    {
        byte[] take = FloatTake(50_000);   // more samples than the reader takes per plane at a time
        take[34] = (byte)bits;
        byte[] plain = [.. take, .. Enumerable.Range(1, extra).Select(i => (byte)(i * 37))];
        using Stream seekable = TakeCodec.DecodeSeekable(new MemoryStream(Packed(plain)), new MemoryStream(), CancellationToken.None);
        Assert.Equal(plain.Length, seekable.Length);
        Random random = new(7);
        for (int round = 0; round < 300; round++)
        {
            int at = round < 4 ? plain.Length - round - 1 : random.Next(plain.Length);   // the last bytes too
            int count = round % 3 == 0 ? 1 : random.Next(1, 70_000);
            byte[] got = new byte[count];
            seekable.Position = at;
            int read = seekable.Read(got, 0, count);
            Assert.Equal(Math.Min(count, plain.Length - at), read);
            Assert.True(plain.AsSpan(at, read).SequenceEqual(got.AsSpan(0, read)), $"read of {count} at {at}");
        }

        seekable.Position = 0;
        using MemoryStream all = new();
        seekable.CopyTo(all);
        Assert.Equal(plain, all.ToArray());
    }

    [Fact]
    public void A_sixteen_bit_take_keeps_the_first_format()
    {
        byte[] plain = Wav.Encode([.. Enumerable.Range(0, 50_000).Select(i => (short)(3000 * Math.Sin(i * 0.02)))], 44100);
        byte[] packed = Packed(plain);
        Assert.Equal(1, packed[4]);
        Assert.Equal(plain, Unpacked(packed));
    }

    [Fact]
    public void A_wide_container_with_an_impossible_number_of_planes_is_refused()
    {
        byte[] packed = Packed(FloatTake(10_000));
        packed[13] = 9;
        Assert.Throws<InvalidDataException>(() => Unpacked(packed));
    }

    [Fact]
    public void Decoding_a_float_take_holds_at_most_the_take_and_a_quarter_of_it()
    {
        byte[] plain = FloatTake(6_000_000);   // 48 MB
        byte[] packed = Packed(plain);
        Unpacked(Packed(FloatTake(1000)));   // warm up the code paths
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] back = Unpacked(packed);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(plain, back);
        Assert.InRange(allocated, plain.Length, (plain.Length * 5L / 4) + (4 << 20));
    }

    // a float take packed once by the first code that wrote the wide format and never made again
    private static string FrozenWide => Path.Combine(Ample.Testing.RepoRoot.Folder, "tests", "Ample.Storage.Tests", "fixtures", "take-codec", "v2-float.ampz");

    private const string FrozenWideTake = "0cadc66eff323db5300d68d093c041495ef4c48c037862489e40a9abe6324437";

    [Fact]
    public void A_frozen_wide_container_reads_back_with_both_readers()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_UPDATE_FORMAT_FIXTURES") == "1" && !File.Exists(FrozenWide))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FrozenWide)!);
            byte[] plain = [.. FloatTake(4000), 7];
            File.WriteAllBytes(FrozenWide, Packed(plain));
        }

        byte[] packed = File.ReadAllBytes(FrozenWide);
        Assert.Equal(2, packed[4]);
        Assert.Equal(4, packed[13]);
        byte[] whole = Unpacked(packed);
        Assert.Equal(FrozenWideTake, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(whole)));
        using Stream seekable = TakeCodec.DecodeSeekable(new MemoryStream(packed), new MemoryStream(), CancellationToken.None);
        using MemoryStream read = new();
        seekable.CopyTo(read);
        Assert.Equal(whole, read.ToArray());
    }
}
