using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// Plan D step 1 (2026-12-19): a packed take is decoded with at most one and a half times its size in memory, into the same bytes at every length,
/// and data on its way in is written next to where it goes, so the move into place is a rename on the same drive.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class TakeQuickWinTests
{
    private static byte[] Noise(int length)
    {
        byte[] bytes = new byte[length];
        uint x = 2463534242;
        for (int i = 0; i < length; i++)
        {
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            bytes[i] = (byte)(i % 7 == 0 ? 0 : x);
        }

        return bytes;
    }

    private static byte[] Packed(byte[] plain)
    {
        using MemoryStream packed = new();
        TakeCodec.Encode(plain, packed);
        return packed.ToArray();
    }

    // 0 and 1: no pairs; 33554437: the low bytes fill more than one part of 16 MB and the length is odd
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(1048577)]
    [InlineData(33554437)]
    public void A_packed_take_decodes_to_the_same_bytes_at_every_length(int length)
    {
        byte[] plain = Noise(length);
        Assert.Equal(plain, TakeCodec.Decode(new MemoryStream(Packed(plain))));
    }

    [Fact]
    public void Decoding_takes_at_most_one_and_a_half_times_the_take()
    {
        const int length = 48 * 1024 * 1024;
        byte[] packed = Packed(Noise(length));
        TakeCodec.Decode(new MemoryStream(packed));   // warm up the code paths
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] plain = TakeCodec.Decode(new MemoryStream(packed));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(length, plain.Length);
        Assert.InRange(allocated, length, (length * 3L / 2) + (4 << 20));   // before: about 4 times the take
    }

    [Fact]
    public void Packing_makes_no_copy_of_the_whole_take()
    {
        const int length = 48 * 1024 * 1024;
        byte[] plain = Noise(length);
        Packed(plain);   // warm up the code paths
        using MemoryStream sink = new(length + (1 << 20));
        long before = GC.GetAllocatedBytesForCurrentThread();
        TakeCodec.Encode(plain, sink);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(allocated, 0, 4 << 20);   // before: a shuffled copy of the take (48 MB)
        Assert.Equal(plain, TakeCodec.Decode(new MemoryStream(sink.ToArray())));
    }

    [Fact]
    public async Task Data_on_its_way_in_is_written_on_the_drive_of_the_data_path()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string elsewhere = Path.Combine(Path.GetDirectoryName(root)!, "data-elsewhere");
        try
        {
            Directory.CreateDirectory(elsewhere);
            (StorageSettings.Default with { DataPath = elsewhere }).Save(root);
            string temp = bank.TempFor();
            Assert.Equal(Path.Combine(Path.GetFullPath(elsewhere), "tmp"), Path.GetDirectoryName(temp));
            string id = await bank.PutDataAsync(TakeFixtures.Bytes("on the other folder"));
            using Stream read = bank.OpenData(id);
            Assert.Equal(19, read.Length);
            Assert.Empty(Directory.GetFiles(Path.Combine(elsewhere, "tmp")));
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }
}
