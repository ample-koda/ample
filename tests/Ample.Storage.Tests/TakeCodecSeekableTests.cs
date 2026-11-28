using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>A compressed take read from any point (TakeCodec.DecodeSeekable) gives exactly the bytes the whole decode gives.</summary>
[Trait("Category", "Takebank")]
public sealed class TakeCodecSeekableTests
{
    private static byte[] Bytes(int length, int seed)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static MemoryStream Container(byte[] plain)
    {
        MemoryStream container = new();
        TakeCodec.Encode(plain, container);
        container.Position = 0;
        return container;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(70_001)]   // odd: the last byte sits after both planes
    [InlineData(70_002)]
    public void Every_byte_read_from_any_point_and_in_any_size_is_the_byte_of_the_plain_take(int length)
    {
        byte[] plain = Bytes(length, length);
        using MemoryStream container = Container(plain);
        using Stream seekable = TakeCodec.DecodeSeekable(container, new MemoryStream(), CancellationToken.None);
        Assert.Equal(length, seekable.Length);

        byte[] whole = new byte[length];
        seekable.Position = 0;
        int read = 0;
        while (read < length) read += seekable.Read(whole, read, length - read);
        Assert.Equal(plain, whole);

        Random random = new(7);
        int[] edges = [0, 1, length / 2, (length / 2) + 1, Math.Max(0, length - 1), Math.Max(0, length - 2)];
        foreach (int start in edges.Concat(Enumerable.Range(0, 40).Select(_ => random.Next(Math.Max(1, length)))))
        {
            foreach (int size in new[] { 1, 2, 3, 17, 32_769 })
            {
                if (start > length) continue;
                seekable.Seek(start, SeekOrigin.Begin);
                byte[] got = new byte[size];
                int n = seekable.Read(got, 0, size);
                int expected = Math.Min(size, length - start);
                Assert.Equal(expected, n);
                Assert.Equal(plain.AsSpan(start, expected).ToArray(), got.AsSpan(0, n).ToArray());
                Assert.Equal(start + n, seekable.Position);
            }
        }

        seekable.Seek(0, SeekOrigin.End);
        Assert.Equal(0, seekable.Read(new byte[4], 0, 4));   // nothing after the end
    }

    [Fact]
    public void A_container_that_ends_before_its_length_is_refused_and_the_scratch_is_released()
    {
        byte[] plain = Bytes(100_000, 3);
        using MemoryStream full = Container(plain);
        using MemoryStream cut = new(full.ToArray()[..(int)(full.Length / 2)]);
        MemoryStream scratch = new();
        Assert.Throws<InvalidDataException>(() => TakeCodec.DecodeSeekable(cut, scratch, CancellationToken.None));
        Assert.False(scratch.CanRead);   // disposed on failure, as the remarks say
    }

    [Fact]
    public void A_scratch_that_cannot_seek_is_refused()
    {
        using MemoryStream container = Container(Bytes(10, 1));
        Assert.Throws<ArgumentException>(() => TakeCodec.DecodeSeekable(container, new NoSeek(), CancellationToken.None));
    }

    private sealed class NoSeek : MemoryStream
    {
        public override bool CanSeek => false;
    }
}
