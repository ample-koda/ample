using System.Buffers.Binary;
using System.IO.Compression;

namespace Ample.Storage.Takes;

/// <summary>
/// How a WAV take is kept on disk: a small container around a byte-plane shuffle of the 16 bit samples and Brotli. Lossless (the decoded bytes are the
/// same bytes, so the content address, the plan ids and every take id stay as they were); silence and quiet passages shrink to almost nothing.
/// Files that do not start with the container's magic are plain data and are read as they are.
/// </summary>
public static partial class TakeCodec
{
    private static readonly byte[] Magic = "AMPZ"u8.ToArray();
    private const int HeaderLength = 4 + 1 + 8;
    private const byte Version = 1;

    /// <summary>The longest take that is read back: a 1 GiB take is about 95 minutes of 24-bit stereo at 48 kHz.</summary>
    private const long MaxLength = 1L << 30;

    /// <summary>The smallest blob that is worth compressing.</summary>
    public const int MinimumLength = 64 * 1024;

    /// <summary>Determines whether the bytes are a WAV file (the only data compressed).</summary>
    public static bool IsWav(ReadOnlySpan<byte> start) => start.Length >= 12 && start[..4].SequenceEqual("RIFF"u8) && start.Slice(8, 4).SequenceEqual("WAVE"u8);

    /// <summary>Determines whether the bytes start the container.</summary>
    public static bool IsContainer(ReadOnlySpan<byte> start) => start.Length >= 4 && start[..4].SequenceEqual(Magic);

    /// <summary>Writes the container for <paramref name="plain"/>.</summary>
    public static void Encode(ReadOnlySpan<byte> plain, Stream output)
    {
        Span<byte> header = stackalloc byte[HeaderLength];
        Magic.CopyTo(header);
        header[4] = Version;
        BinaryPrimitives.WriteInt64LittleEndian(header[5..], plain.Length);
        output.Write(header);
        // low bytes of all samples first, then the high bytes: the high bytes of audio are smooth and compress far better apart. They go to the compressor a
        // chunk at a time, never as a shuffled copy of the whole take (plan D, 2026-12-19); the decoded bytes are the same.
        using BrotliStream brotli = new(output, new BrotliCompressionOptions { Quality = 4 }, leaveOpen: true);
        byte[] chunk = new byte[1 << 20];
        int pairs = plain.Length / 2;
        for (int half = 0; half < 2; half++)
        {
            for (int start = 0; start < pairs; start += chunk.Length)
            {
                int n = Math.Min(chunk.Length, pairs - start);
                for (int i = 0; i < n; i++)
                {
                    chunk[i] = plain[(2 * (start + i)) + half];
                }

                brotli.Write(chunk, 0, n);
            }
        }

        if ((plain.Length & 1) == 1)
        {
            brotli.WriteByte(plain[^1]);
        }
    }

    private const int PartLength = 1 << 24;   // the low bytes are kept in parts of 16 MB as the decompression delivers them

    private static void KeepLow(List<byte[]> low, int at, ReadOnlySpan<byte> bytes, int pairs)
    {
        while (bytes.Length > 0)
        {
            int part = at / PartLength;
            int offset = at % PartLength;
            if (part == low.Count)
            {
                low.Add(new byte[Math.Min(PartLength, pairs - (part * PartLength))]);   // the last part only as long as the low bytes
            }

            int n = Math.Min(bytes.Length, low[part].Length - offset);
            bytes[..n].CopyTo(low[part].AsSpan(offset));
            bytes = bytes[n..];
            at += n;
        }
    }

    // the result, with the low bytes in their places; the parts are let go
    private static byte[] Interleave(List<byte[]> low, long length, int pairs)
    {
        byte[] plain = new byte[length];
        for (int p = 0, to = 0; p < low.Count; p++)
        {
            byte[] part = low[p];
            int count = Math.Min(PartLength, pairs - (p * PartLength));
            for (int j = 0; j < count; j++, to += 2)
            {
                plain[to] = part[j];
            }
        }

        low.Clear();
        return plain;
    }

    /// <summary>Reads a container back into the original bytes.</summary>
    public static byte[] Decode(Stream container)
    {
        Span<byte> header = stackalloc byte[HeaderLength];
        container.ReadExactly(header);
        if (!IsContainer(header) || header[4] != Version)
        {
            throw new InvalidDataException("This is not a take container of a known version.");
        }

        long length = BinaryPrimitives.ReadInt64LittleEndian(header[5..]);
        if (length < 0 || length > MaxLength)
        {
            throw new InvalidDataException("The take container names an impossible length.");
        }

        // the stream holds the low byte of every pair, then the high bytes, then an odd last byte. The length is what the file says about itself, so
        // memory grows with what really comes out (#1068): the low bytes are kept in parts, and the result is made only when all of them came (half the
        // length is then real output); the high bytes go straight to their place. At most one and a half times the take, never a copy of all of it
        // (before: the collected bytes, their copy and the result, plan D step 1, 2026-12-19).
        int pairs = (int)(length / 2);
        List<byte[]> low = [];
        byte[]? plain = null;
        using (BrotliStream brotli = new(container, CompressionMode.Decompress, leaveOpen: true))
        {
            byte[] chunk = new byte[1 << 20];
            long at = 0;
            while (at < length)
            {
                int read = brotli.Read(chunk, 0, (int)Math.Min(chunk.Length, length - at));
                if (read == 0)
                {
                    throw new InvalidDataException("The take container ends before the length it names.");
                }

                int i = 0;
                if (at < pairs)
                {
                    int n = (int)Math.Min(read, pairs - at);
                    KeepLow(low, (int)at, chunk.AsSpan(0, n), pairs);
                    at += n;
                    i = n;
                }

                if (i < read)
                {
                    plain ??= Interleave(low, length, pairs);
                    int highs = (int)Math.Max(0, Math.Min(read - i, (2L * pairs) - at));
                    int to = (int)(((at - pairs) * 2) + 1);
                    for (int k = 0; k < highs; k++, to += 2)
                    {
                        plain[to] = chunk[i + k];
                    }

                    at += highs;
                    i += highs;
                    if (i < read)
                    {
                        plain[^1] = chunk[i];
                        at++;
                    }
                }
            }
        }

        return plain ?? Interleave(low, length, pairs);
    }
}
