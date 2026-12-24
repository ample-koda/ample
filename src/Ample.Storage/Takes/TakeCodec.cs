using System.Buffers.Binary;
using System.IO.Compression;

namespace Ample.Storage.Takes;

/// <summary>
/// How a WAV take is kept on disk: a small container around a byte-plane shuffle of the samples (one plane per byte of a sample) and Brotli. Lossless (the decoded bytes are the
/// same bytes, so the content address, the plan ids and every take id stay as they were); silence and quiet passages shrink to almost nothing.
/// Files that do not start with the container's magic are plain data and are read as they are.
/// </summary>
public static partial class TakeCodec
{
    private static readonly byte[] Magic = "AMPZ"u8.ToArray();
    private const int HeaderLength = 4 + 1 + 8;
    private const byte Version = 1;   // two planes (16 bit samples)
    private const byte WideVersion = 2;   // the header has one more byte: the planes, one per byte of a sample (3 or 4)

    /// <summary>The longest take that is read back: a 1 GiB take is about 95 minutes of 24-bit stereo at 48 kHz.</summary>
    private const long MaxLength = 1L << 30;

    /// <summary>The smallest blob that is worth compressing.</summary>
    public const int MinimumLength = 64 * 1024;

    /// <summary>Determines whether the bytes are a WAV file (the only data compressed).</summary>
    public static bool IsWav(ReadOnlySpan<byte> start) => start.Length >= 12 && start[..4].SequenceEqual("RIFF"u8) && start.Slice(8, 4).SequenceEqual("WAVE"u8);

    /// <summary>Determines whether the bytes start the container.</summary>
    public static bool IsContainer(ReadOnlySpan<byte> start) => start.Length >= 4 && start[..4].SequenceEqual(Magic);

    /// <summary>
    /// The planes of a WAV: one per byte of its samples (24 bit: 3, 32 bit float: 4), else 2. Two planes of a float take left its sign and exponent mixed
    /// with the mantissa (0.545 of the plain size on a synthetic song against 0.262 with four planes, plan D step 4, 2026-12-19).
    /// </summary>
    public static int Planes(ReadOnlySpan<byte> wav)
    {
        if (wav.Length < 36 || !IsWav(wav) || !wav.Slice(12, 4).SequenceEqual("fmt "u8))
        {
            return 2;
        }

        int bits = BinaryPrimitives.ReadInt16LittleEndian(wav[34..]);
        return bits is 24 or 32 ? bits / 8 : 2;
    }

    /// <summary>Writes the container for <paramref name="plain"/>.</summary>
    public static void Encode(ReadOnlySpan<byte> plain, Stream output)
    {
        int planes = Planes(plain);
        Span<byte> header = stackalloc byte[HeaderLength + 1];
        Magic.CopyTo(header);
        header[4] = planes == 2 ? Version : WideVersion;   // a 16 bit take keeps the first format, byte for byte
        BinaryPrimitives.WriteInt64LittleEndian(header[5..], plain.Length);
        header[HeaderLength] = (byte)planes;
        output.Write(header[..(planes == 2 ? HeaderLength : HeaderLength + 1)]);
        // the first byte of every sample, then the second, and so on: the high bytes of audio are smooth and compress far better apart. They go to the
        // compressor a chunk at a time, never as a shuffled copy of the whole take (plan D, 2026-12-19); the decoded bytes are the same.
        using BrotliStream brotli = new(output, new BrotliCompressionOptions { Quality = 4 }, leaveOpen: true);
        byte[] chunk = new byte[1 << 20];
        int groups = plain.Length / planes;
        for (int plane = 0; plane < planes; plane++)
        {
            for (int first = 0; first < groups; first += chunk.Length)
            {
                int n = Math.Min(chunk.Length, groups - first);
                for (int i = 0; i < n; i++)
                {
                    chunk[i] = plain[(planes * (first + i)) + plane];
                }

                brotli.Write(chunk, 0, n);
            }
        }

        brotli.Write(plain[(groups * planes)..]);   // the bytes after the last whole sample
    }

    private const int PartLength = 1 << 24;   // the first plane is kept in parts of 16 MB as the decompression delivers it

    private static void KeepFirst(List<byte[]> first, int at, ReadOnlySpan<byte> bytes, int groups)
    {
        while (bytes.Length > 0)
        {
            int part = at / PartLength;
            int offset = at % PartLength;
            if (part == first.Count)
            {
                first.Add(new byte[Math.Min(PartLength, groups - (part * PartLength))]);   // the last part only as long as the plane
            }

            int n = Math.Min(bytes.Length, first[part].Length - offset);
            bytes[..n].CopyTo(first[part].AsSpan(offset));
            bytes = bytes[n..];
            at += n;
        }
    }

    // the result, with the first plane in its places; the parts are let go
    private static byte[] Interleave(List<byte[]> first, long length, int groups, int planes)
    {
        byte[] plain = new byte[length];
        for (int p = 0, to = 0; p < first.Count; p++)
        {
            byte[] part = first[p];
            int count = Math.Min(PartLength, groups - (p * PartLength));
            for (int j = 0; j < count; j++, to += planes)
            {
                plain[to] = part[j];
            }
        }

        first.Clear();
        return plain;
    }

    /// <summary>Reads a container back into the original bytes.</summary>
    public static byte[] Decode(Stream container)
    {
        Span<byte> header = stackalloc byte[HeaderLength];
        container.ReadExactly(header);
        if (!IsContainer(header) || header[4] is not (Version or WideVersion))
        {
            throw new InvalidDataException("This is not a take container of a known version.");
        }

        int planes = 2;
        if (header[4] == WideVersion)
        {
            planes = container.ReadByte();
            if (planes is not (3 or 4))
            {
                throw new InvalidDataException("The take container names an impossible number of planes.");
            }
        }

        long length = BinaryPrimitives.ReadInt64LittleEndian(header[5..]);
        if (length < 0 || length > MaxLength)
        {
            throw new InvalidDataException("The take container names an impossible length.");
        }

        // the stream holds the first plane, then the others, then the bytes after the last whole sample. The length is what the file says about itself,
        // so memory grows with what really comes out (#1068): the first plane is kept in parts, and the result is made only when all of it came (a
        // half or a quarter of the length is then real output); the other planes go straight to their places. At most the take and its first plane,
        // never a copy of all of it (before: the collected bytes, their copy and the result, plan D step 1, 2026-12-19).
        int groups = (int)(length / planes);
        long whole = (long)groups * planes;
        List<byte[]> first = [];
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
                if (at < groups)
                {
                    int n = (int)Math.Min(read, groups - at);
                    KeepFirst(first, (int)at, chunk.AsSpan(0, n), groups);
                    at += n;
                    i = n;
                }

                if (i < read)
                {
                    plain ??= Interleave(first, length, groups, planes);
                }

                while (i < read && at < whole)
                {
                    int plane = (int)(at / groups);
                    long inPlane = at - ((long)plane * groups);
                    int n = (int)Math.Min(read - i, groups - inPlane);
                    long to = (inPlane * planes) + plane;
                    for (int k = 0; k < n; k++, to += planes)
                    {
                        plain![to] = chunk[i + k];
                    }

                    at += n;
                    i += n;
                }

                if (i < read)
                {
                    chunk.AsSpan(i, read - i).CopyTo(plain!.AsSpan((int)at));   // the bytes after the last whole sample
                    at += read - i;
                }
            }
        }

        return plain ?? Interleave(first, length, groups, planes);
    }
}
