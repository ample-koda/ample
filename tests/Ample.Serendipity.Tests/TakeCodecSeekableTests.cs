using System.Buffers.Binary;
using System.IO;
using Ample.Storage.Takes;

namespace Ample.Serendipity.Tests;

/// <summary>Checks byte-for-byte take decoding and seeking across odd and even plane boundaries.</summary>
public sealed class TakeCodecSeekableTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(31)]
    [InlineData(65539)]
    public void Seekable_decoding_matches_the_original_at_every_kind_of_boundary(int length)
    {
        byte[] original = Enumerable.Range(0, length).Select(i => (byte)((i * 31 + 7) % 256)).ToArray();
        using MemoryStream packed = new();
        TakeCodec.Encode(original, packed);
        packed.Position = 0;
        using Stream decoded = TakeCodec.DecodeSeekable(packed, new MemoryStream(), CancellationToken.None);
        using MemoryStream copied = new();
        decoded.CopyTo(copied);
        Assert.Equal(original, copied.ToArray());
        foreach (int position in new[] { 0, 1, length / 2, Math.Max(0, length - 2), length })
        {
            if (position > length) continue;
            decoded.Position = position;
            byte[] slice = new byte[Math.Min(17, length - position)];
            decoded.ReadExactly(slice);
            Assert.Equal(original.Skip(position).Take(slice.Length), slice);
        }
    }

    [Fact]
    public void A_cancelled_decode_disposes_its_scratch()
    {
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        using MemoryStream packed = new();
        MemoryStream scratch = new();
        Assert.Throws<OperationCanceledException>(() => TakeCodec.DecodeSeekable(packed, scratch, cancelled.Token));
        Assert.False(scratch.CanRead);
    }

    [Fact]
    public void An_impossible_declared_length_is_rejected_before_decompression()
    {
        byte[] header = new byte[13];
        "AMPZ"u8.CopyTo(header);
        header[4] = 1;
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(5), (1L << 30) + 1);
        using MemoryStream packed = new(header);
        MemoryStream scratch = new();
        Assert.Throws<InvalidDataException>(() => TakeCodec.DecodeSeekable(packed, scratch, CancellationToken.None));
        Assert.False(scratch.CanRead);
    }
}
